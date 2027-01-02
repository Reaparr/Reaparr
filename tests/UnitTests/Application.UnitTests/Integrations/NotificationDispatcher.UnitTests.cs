using System.Net;
using System.Threading.Channels;

namespace Reaparr.Application.UnitTests;

public class NotificationDispatcherUnitTests : BaseUnitTest
{
    [Test]
    [Arguments(204, TestConnectionStatus.Success)]
    [Arguments(403, TestConnectionStatus.InvalidApiKey)]
    [Arguments(405, TestConnectionStatus.Unknown)]
    [Arguments(501, TestConnectionStatus.Unknown)]
    [Arguments(503, TestConnectionStatus.ConnectionFailed)]
    public async Task ShouldCheckOnlyConfiguredDestinationsWithoutSendingNotifications(
        int code,
        TestConnectionStatus expected
    )
    {
        // Arrange
        await SetupDatabase(68740 + code);
        var db = IDbContext;
        var webhook = new WebhookIntegration
        {
            Id = Guid.NewGuid(),
            DisplayName = "Webhook",
            Enabled = true,
            Url = "https://receiver.test/hook",
            HeaderName = "X-Integration-Secret",
            HeaderValue = "test",
            DisabledEvents = [NotificationEvent.InstanceReady],
        };
        var apprise = new AppriseIntegration
        {
            Id = Guid.NewGuid(),
            DisplayName = "Apprise",
            Enabled = true,
            Url = "https://receiver.test/base/",
            ConfigId = "a/b",
        };
        var disabled = new AppriseIntegration
        {
            Id = Guid.NewGuid(),
            DisplayName = "Disabled",
            Enabled = false,
            Url = apprise.Url,
            ConfigId = "disabled",
        };
        var incomplete = new AppriseIntegration
        {
            Id = Guid.NewGuid(),
            DisplayName = "Incomplete",
            Enabled = true,
            Url = apprise.Url,
            ConfigId = " ",
        };
        db.WebhookNotificationIntegrations.Add(webhook);
        db.AppriseNotificationIntegrations.AddRange(apprise, disabled, incomplete);
        await db.SaveChangesAsync(CancellationToken);
        var requests = new System.Collections.Concurrent.ConcurrentBag<string>();
        using var receiver = new DelegateReceiver(
            (request, _) =>
            {
                request.Method.ShouldBe(HttpMethod.Head);
                request.Content.ShouldBeNull();
                request.Options.TryGetValue(NotificationDispatcher.NotificationRequest, out var marked).ShouldBeTrue();
                marked.ShouldBeTrue();
                var path = request.RequestUri!.AbsolutePath;
                requests.Add(path);
                if (path == "/hook")
                {
                    request.Headers.GetValues("X-Integration-Secret").Single().ShouldBe("test");
                    throw new HttpRequestException("private failure");
                }
                return Task.FromResult(new HttpResponseMessage((HttpStatusCode)code));
            }
        );
        using var dispatcher = CreateDispatcher(new DispatchClock(), receiver);
        dispatcher.GetStartupCheck(webhook).ShouldBeNull();

        // Act
        await dispatcher.CheckDestinationsOnStartupAsync(CancellationToken);

        // Assert
        dispatcher
            .GetStartupCheck(apprise)
            .ShouldBe(
                new TestConnectionResult
                {
                    Status = expected,
                    HttpStatusCode = code,
                    TestedAt = DateTime.UnixEpoch,
                }
            );
        dispatcher
            .GetStartupCheck(webhook)
            .ShouldBe(
                new TestConnectionResult
                {
                    Status = TestConnectionStatus.ConnectionFailed,
                    TestedAt = DateTime.UnixEpoch,
                }
            );
        dispatcher.GetStartupCheck(disabled).ShouldBeNull();
        dispatcher.GetStartupCheck(incomplete).ShouldBeNull();
        webhook.HeaderValue = "changed";
        apprise.ConfigId = "other";
        dispatcher.GetStartupCheck(webhook).ShouldBeNull();
        dispatcher.GetStartupCheck(apprise).ShouldBeNull();
        requests.Order().ShouldBe(["/base/notify/a%2Fb", "/hook"]);
        Mock.Mock<ITelemetry>()
            .Verify(
                x =>
                    x.NotificationDeliveryFinished(
                        It.IsAny<NotificationTransport>(),
                        It.IsAny<NotificationEvent>(),
                        It.IsAny<int?>()
                    ),
                Times.Never()
            );
    }

    [Test]
    [Arguments(null, null, null)]
    [Arguments("", "", null)]
    [Arguments("", "unused", null)]
    [Arguments("X-Integration-Secret", "", null)]
    [Arguments("X-Integration-Secret", "test", "test")]
    public async Task ShouldSendOnlyCompleteWebhookHeaders_WhenProbingAndDelivering(
        string? name,
        string? value,
        string? expectedSecret
    )
    {
        // Arrange
        await SetupDatabase(68741);
        var db = IDbContext;
        var webhook = new WebhookIntegration
        {
            Id = Guid.NewGuid(),
            DisplayName = "Webhook",
            Enabled = true,
            Url = "https://receiver.test/hook",
            HeaderName = name,
            HeaderValue = value,
            DisabledEvents = [],
        };
        db.WebhookNotificationIntegrations.Add(webhook);
        await db.SaveChangesAsync(CancellationToken);
        var requests = Channel.CreateUnbounded<(HttpMethod Method, string Url, string? Secret)>();
        using var receiver = new DelegateReceiver(
            async (request, ct) =>
            {
                var secret = request.Headers.TryGetValues("X-Integration-Secret", out var values)
                    ? values.Single()
                    : null;
                await requests.Writer.WriteAsync((request.Method, request.RequestUri!.AbsoluteUri, secret), ct);
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }
        );
        using var dispatcher = CreateDispatcher(new DispatchClock(), receiver);
        await dispatcher.SetupAsync(CancellationToken);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(5));

        // Act
        await dispatcher.CheckDestinationsOnStartupAsync(deadline.Token);
        var admitted = dispatcher.TrackInstanceReady();

        // Assert
        dispatcher.GetStartupCheck(webhook)!.Status.ShouldBe(TestConnectionStatus.Success);
        admitted.ShouldBeTrue();
        (await requests.Reader.ReadAsync(deadline.Token)).ShouldBe((HttpMethod.Head, webhook.Url, expectedSecret));
        (await requests.Reader.ReadAsync(deadline.Token)).ShouldBe((HttpMethod.Post, webhook.Url, expectedSecret));
    }

    [Test]
    public async Task ShouldNotReportConnectionFailure_WhenStartupCheckIsCancelled()
    {
        // Arrange
        await SetupDatabase(68741);
        var db = IDbContext;
        var apprise = new AppriseIntegration
        {
            Id = Guid.NewGuid(),
            DisplayName = "Alerts",
            Enabled = true,
            Url = "https://receiver.test",
            ConfigId = "alerts",
        };
        db.AppriseNotificationIntegrations.Add(apprise);
        await db.SaveChangesAsync(CancellationToken);
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var response = new TaskCompletionSource<HttpResponseMessage>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        using var receiver = new DelegateReceiver(
            (_, token) =>
            {
                started.SetResult();
                return response.Task.WaitAsync(token);
            }
        );
        using var dispatcher = CreateDispatcher(new DispatchClock(), receiver);

        // Act
        var check = dispatcher.CheckDestinationsOnStartupAsync(stopping.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
        await stopping.CancelAsync();

        // Assert
        await Should.ThrowAsync<OperationCanceledException>(check);
        dispatcher.GetStartupCheck(apprise).ShouldBeNull();
    }

    [Test]
    public async Task ShouldReadLegacyDisabledEventsWithoutChangingRetainedSelections()
    {
        await SetupDatabase(68731);
        var db = (DbContext)IDbContext;
        var ids = Guid.NewGuid();
        const string legacy = "[3,4,5,17,18,19]";
        await db.Database.ExecuteSqlAsync(
            $"INSERT INTO IntegrationsWebhook (Id, DisplayName, Enabled, Url, DisabledEvents) VALUES ({ids}, 'Webhook', 1, 'https://receiver.test', {legacy})",
            CancellationToken
        );
        await db.Database.ExecuteSqlAsync(
            $"INSERT INTO IntegrationsApprise (Id, DisplayName, Enabled, Url, ConfigId, DisabledEvents) VALUES ({ids}, 'Apprise', 1, 'https://receiver.test', 'alerts', {legacy})",
            CancellationToken
        );

        var webhook = await IDbContext.WebhookNotificationIntegrations.SingleAsync(CancellationToken);
        var apprise = await IDbContext.AppriseNotificationIntegrations.SingleAsync(CancellationToken);
        NotificationEvent[] expected =
        [
            NotificationEvent.DownloadCompleted,
            NotificationEvent.DownloadFailed,
            NotificationEvent.ReaparrUpdateAvailable,
        ];
        webhook.ToDTO().DisabledEvents.ShouldBe(expected);
        apprise.ToDTO().DisabledEvents.ShouldBe(expected);
        JsonSerializer
            .Deserialize<NotificationEvent>("\"download.finished\"")
            .ShouldBe(NotificationEvent.DownloadFinished);
        JsonSerializer
            .Deserialize<NotificationEvent>("\"library_inventory.changed\"")
            .ShouldBe(NotificationEvent.LibraryInventoryChanged);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldLogDeliveryFailureWithoutRequestDetails(bool transportFailure)
    {
        await SetupDatabase(transportFailure ? 68734 : 68732);
        var db = IDbContext;
        var id = Guid.NewGuid();
        db.WebhookNotificationIntegrations.Add(
            new WebhookIntegration
            {
                Id = id,
                DisplayName = "Delivery failure",
                Enabled = true,
                Url = "https://receiver.test/private-path",
                HeaderName = "X-Integration-Secret",
                HeaderValue = "private-header",
                DisabledEvents = [],
            }
        );
        await db.SaveChangesAsync(CancellationToken);
        var sink = new DeliveryLogSink();
        await using var logger = new LoggerConfiguration().MinimumLevel.Verbose().WriteTo.Sink(sink).CreateLogger();
        var factory = new Mock<IHttpClientFactory>();
        factory
            .Setup(x => x.CreateClient(HttpClientModule.NotificationClientName))
            .Returns(() =>
                new HttpClient(
                    new DelegateReceiver(
                        (_, _) =>
                            transportFailure
                                ? Task.FromException<HttpResponseMessage>(new HttpRequestException("private-exception"))
                                : Task.FromResult(
                                    new HttpResponseMessage(HttpStatusCode.FailedDependency)
                                    {
                                        Content = new StringContent("private-response"),
                                    }
                                )
                    )
                )
            );
        var telemetry = new Mock<ITelemetry>();
        using var dispatcher = new NotificationDispatcher(
            logger,
            Mock.Container.Resolve<IReaparrDbContextFactory>(),
            TimeProvider.System,
            factory.Object,
            Mock.Container.Resolve<IAppBuildInfo>(),
            Mock.Container.Resolve<IAppRuntimeInfo>(),
            telemetry.Object
        );
        await dispatcher.SetupAsync(CancellationToken);

        dispatcher.TrackInstanceReady().ShouldBeTrue();
        var entry = await sink.Delivery.Task.WaitAsync(TimeSpan.FromSeconds(25), CancellationToken);
        telemetry.Verify(
            x =>
                x.NotificationDeliveryFinished(
                    NotificationTransport.Webhook,
                    NotificationEvent.InstanceReady,
                    transportFailure ? null : 424
                ),
            Times.Once
        );

        entry.Level.ShouldBe(Serilog.Events.LogEventLevel.Verbose);
        entry.Exception.ShouldBeNull();
        entry.Properties["DestinationId"].ShouldBe(new Serilog.Events.ScalarValue(id));
        entry.Properties["EventType"].ShouldBe(new Serilog.Events.ScalarValue(NotificationEvent.InstanceReady));
        entry
            .Properties[transportFailure ? "ErrorType" : "StatusCode"]
            .ShouldBe(new Serilog.Events.ScalarValue(transportFailure ? nameof(HttpRequestException) : 424));
        entry.RenderMessage().ShouldNotContain("private-");
    }

    [Test]
    public async Task ShouldSendWaitingWorkAfterAGlobalSlotOpens()
    {
        await SetupDatabase(68733);
        var db = IDbContext;
        db.WebhookNotificationIntegrations.AddRange(
            Enumerable
                .Range(0, 17)
                .Select(index => new WebhookIntegration
                {
                    Id = Guid.NewGuid(),
                    DisplayName = $"Receiver {index}",
                    Enabled = true,
                    Url = $"https://receiver.test/{index}",
                    HeaderName = null,
                    HeaderValue = null,
                    DisabledEvents =
                        index == 16 ? [NotificationEvent.InstanceReady] : [NotificationEvent.InstanceShutdownStarted],
                })
        );
        await db.SaveChangesAsync(CancellationToken);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var receipts = Channel.CreateUnbounded<string>();
        using var receiver = new DelegateReceiver(
            async (request, token) =>
            {
                var path = request.RequestUri!.AbsolutePath;
                await receipts.Writer.WriteAsync(path, token);
                if (path == "/0")
                    await release.Task.WaitAsync(token);
                else if (path != "/16")
                    await Task.Delay(Timeout.InfiniteTimeSpan, token);
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }
        );
        using var dispatcher = CreateDispatcher(TimeProvider.System, receiver);
        await dispatcher.SetupAsync(CancellationToken);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));

        dispatcher.TrackInstanceReady().ShouldBeTrue();
        var active = new List<string>(16);
        for (var index = 0; index < 16; index++)
            active.Add(await receipts.Reader.ReadAsync(deadline.Token));
        active.Order().ShouldBe(Enumerable.Range(0, 16).Select(index => $"/{index}").Order());
        dispatcher.TrackInstanceShutdownStarted(false).ShouldBeTrue();
        using var saturated = new CancellationTokenSource(TimeSpan.FromMilliseconds(250));
        await Should.ThrowAsync<OperationCanceledException>(async () =>
            await receipts.Reader.ReadAsync(saturated.Token)
        );
        release.SetResult();

        (await receipts.Reader.ReadAsync(deadline.Token)).ShouldBe("/16");
        Mock.Mock<ITelemetry>()
            .Verify(
                x =>
                    x.NotificationDeliveryFinished(NotificationTransport.Webhook, NotificationEvent.InstanceReady, 204),
                Times.Once()
            );
    }

    private sealed class DelegateReceiver : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _send;

        public DelegateReceiver(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) =>
            _send = send;

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        ) => _send(request, cancellationToken);
    }

    private sealed class DeliveryLogSink : Serilog.Core.ILogEventSink
    {
        public TaskCompletionSource<Serilog.Events.LogEvent> Delivery { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Emit(Serilog.Events.LogEvent logEvent)
        {
            if (logEvent.Properties.ContainsKey("DestinationId") || logEvent.Properties.ContainsKey("EventId"))
                Delivery.TrySetResult(logEvent);
        }
    }

    [Test]
    public async Task ShouldContinueRoutingAfterDestinationResolutionFailure()
    {
        // Arrange
        await SetupDatabase(68729);
        var db = IDbContext;
        db.WebhookNotificationIntegrations.Add(
            new WebhookIntegration
            {
                Id = Guid.NewGuid(),
                DisplayName = "Receiver",
                Enabled = true,
                Url = "https://receiver.test/updates",
                HeaderName = "X-Integration-Secret",
                HeaderValue = "test",
                DisabledEvents = [],
            }
        );
        await db.SaveChangesAsync(CancellationToken);
        using var receiver = new Receiver();
        var factory = new FailingOnceDbContextFactory(Mock.Container.Resolve<IReaparrDbContextFactory>());
        using var dispatcher = CreateDispatcher(new DispatchClock(), receiver, factory);
        await dispatcher.SetupAsync(CancellationToken);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(5));

        // Act
        dispatcher.TrackInstanceReady().ShouldBeTrue();
        dispatcher.TrackInstanceShutdownStarted(false).ShouldBeTrue();
        var receipt = await receiver.Requests.Reader.ReadAsync(deadline.Token);

        // Assert
        using var body = JsonDocument.Parse(receipt.Body);
        body.RootElement.GetProperty("eventType").GetString().ShouldBe("instance.shutdown_started");
    }

    [Test]
    public async Task ShouldRouteUpdateOnlyToSubscribedReceiver()
    {
        // Arrange
        await SetupDatabase(68720);
        var db = IDbContext;
        db.WebhookNotificationIntegrations.AddRange(
            new WebhookIntegration
            {
                Id = Guid.NewGuid(),
                DisplayName = "Subscribed",
                Enabled = true,
                Url = "https://receiver.test/subscribed",
                HeaderName = "X-Integration-Secret",
                HeaderValue = "subscribed",
                DisabledEvents = [],
            },
            new WebhookIntegration
            {
                Id = Guid.NewGuid(),
                DisplayName = "Excluded",
                Enabled = true,
                Url = "https://receiver.test/excluded",
                HeaderName = "X-Integration-Secret",
                HeaderValue = "excluded",
                // 19 is the persisted value for reaparr_update.available in the base revision.
                DisabledEvents = [(NotificationEvent)19],
            }
        );
        await db.SaveChangesAsync(CancellationToken);
        using var receiver = new Receiver();
        using var dispatcher = CreateDispatcher(new DispatchClock(), receiver);
        await dispatcher.SetupAsync(CancellationToken);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(5));

        var checkResult = new AppUpdateCheckResult
        {
            IsUpdateAvailable = true,
            CurrentVersion = "1.2.3",
            NewestVersion = "1.2.4",
            ReleaseNotes =
            [
                new ReleaseNote
                {
                    Version = "1.2.4",
                    Notes = "",
                    ReleaseUrl = "https://github.com/reaparr/releases/1.2.4",
                    ReleaseDate = DateTime.UtcNow,
                    IsDevRelease = false,
                },
                new ReleaseNote
                {
                    Version = "1.2.3",
                    Notes = "",
                    ReleaseUrl = "https://github.com/reaparr/releases/1.2.3",
                    ReleaseDate = DateTime.UtcNow,
                    IsDevRelease = false,
                },
                new ReleaseNote
                {
                    Version = "1.2.4",
                    Notes = "",
                    ReleaseUrl = "http://github.com/reaparr/releases/unverified",
                    ReleaseDate = DateTime.UtcNow,
                    IsDevRelease = false,
                },
            ],
        };
        dispatcher.TrackReaparrUpdateAvailable(checkResult).ShouldBeTrue();
        dispatcher.TrackInstanceReady().ShouldBeTrue();
        var first = await receiver.Requests.Reader.ReadAsync(deadline.Token);
        var second = await receiver.Requests.Reader.ReadAsync(deadline.Token);

        // Assert: the barrier event can reach the excluded lane, but an update cannot precede it there.
        var receipts = new[] { first, second }.ToDictionary(x => x.Path, x => x.Body);
        using var update = JsonDocument.Parse(receipts["/subscribed"]);
        using var barrier = JsonDocument.Parse(receipts["/excluded"]);
        update.RootElement.GetProperty("eventType").GetString().ShouldBe("reaparr_update.available");
        var updatePayload = update.RootElement.GetProperty("data");
        updatePayload.GetProperty("currentVersion").GetString().ShouldBe(checkResult.CurrentVersion);
        updatePayload.GetProperty("availableVersion").GetString().ShouldBe(checkResult.NewestVersion);
        updatePayload
            .GetProperty("releaseUrls")
            .EnumerateArray()
            .Select(x => x.GetString())
            .ShouldBe(["https://github.com/reaparr/releases/1.2.4", "https://github.com/reaparr/releases/1.2.3"]);
        barrier.RootElement.GetProperty("eventType").GetString().ShouldBe("instance.ready");
    }

    [Test]
    public async Task ShouldAnnounceUpdateUntilDeliveredPerDestinationAndVersion()
    {
        await SetupDatabase(68721);
        var db = IDbContext;
        WebhookIntegration Destination(string name) =>
            new()
            {
                Id = Guid.NewGuid(),
                DisplayName = name,
                Enabled = true,
                Url = $"https://receiver.test/{name}",
                HeaderName = "X-Integration-Secret",
                HeaderValue = "test",
                DisabledEvents = [],
            };
        var first = Destination("first");
        db.WebhookNotificationIntegrations.Add(first);
        await db.SaveChangesAsync(CancellationToken);
        using var receiver = new Receiver { FailNextRequest = true };
        using var dispatcher = CreateDispatcher(TimeProvider.System, receiver);
        await dispatcher.SetupAsync(CancellationToken);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        var update = new AppUpdateCheckResult
        {
            CurrentVersion = "1.0.0",
            NewestVersion = "2.0.0",
            IsUpdateAvailable = true,
            ReleaseNotes = [],
        };

        static async Task ExpectUpdate(
            Receiver receiver,
            CancellationToken cancellationToken,
            string path,
            string version
        )
        {
            var request = await receiver.Requests.Reader.ReadAsync(cancellationToken);
            request.Path.ShouldBe(path);
            using var document = JsonDocument.Parse(request.Body);
            document.RootElement.GetProperty("data").GetProperty("availableVersion").GetString().ShouldBe(version);
        }

        dispatcher.TrackReaparrUpdateAvailable(update);
        await ExpectUpdate(receiver, deadline.Token, "/first", "2.0.0");
        dispatcher.TrackReaparrUpdateAvailable(update);
        await ExpectUpdate(receiver, deadline.Token, "/first", "2.0.0");
        var second = Destination("second");
        db.WebhookNotificationIntegrations.Add(second);
        await db.SaveChangesAsync(CancellationToken);
        dispatcher.TrackReaparrUpdateAvailable(update);
        await ExpectUpdate(receiver, deadline.Token, "/second", "2.0.0");
        first.Url = "https://receiver.test/changed";
        await db.SaveChangesAsync(CancellationToken);
        dispatcher.TrackReaparrUpdateAvailable(update);
        await ExpectUpdate(receiver, deadline.Token, "/changed", "2.0.0");
        dispatcher.TrackReaparrUpdateAvailable(update);
        dispatcher.TrackReaparrUpdateAvailable(update with { NewestVersion = "3.0.0" });
        var paths = new List<string>();
        for (var i = 0; i < 2; i++)
        {
            var request = await receiver.Requests.Reader.ReadAsync(deadline.Token);
            using var document = JsonDocument.Parse(request.Body);
            document.RootElement.GetProperty("data").GetProperty("availableVersion").GetString().ShouldBe("3.0.0");
            paths.Add(request.Path);
        }
        paths.Order().ShouldBe(["/changed", "/second"]);
    }

    [Test]
    [Arguments(DownloadStatus.SourceUnavailable, "source_unavailable")]
    public async Task ShouldAdmitFailureOnlyWhenTheFileHasThatStatus(DownloadStatus status, string reason)
    {
        // Arrange
        await SetupDatabase(68722, config => config.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        var file = await db.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        var key = file.ToKey();
        db.WebhookNotificationIntegrations.Add(
            new WebhookIntegration
            {
                Id = Guid.NewGuid(),
                DisplayName = "Failed download receiver",
                Enabled = true,
                Url = "https://receiver.test/failed",
                HeaderName = "X-Integration-Secret",
                HeaderValue = "test",
                DisabledEvents = [],
            }
        );
        await db.SaveChangesAsync(CancellationToken);
        using var receiver = new Receiver();
        using var dispatcher = CreateDispatcher(new DispatchClock(), receiver);
        await dispatcher.SetupAsync(CancellationToken);
        await db.SetDownloadStatus(key, DownloadStatus.MovePaused);

        // Act
        var rejected = await dispatcher.TrackDownloadFailedAsync(key.Id, key.Type, status);
        await db.SetDownloadStatus(key, status);
        var accepted = await dispatcher.TrackDownloadFailedAsync(key.Id, key.Type, status);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(5));
        var receipt = await receiver.Requests.Reader.ReadAsync(deadline.Token);

        // Assert
        rejected.ShouldBeFalse();
        accepted.ShouldBeTrue();
        receipt.Path.ShouldBe("/failed");
        using var envelope = JsonDocument.Parse(receipt.Body);
        envelope.RootElement.GetProperty("eventType").GetString().ShouldBe("download.failed");
        var data = envelope.RootElement.GetProperty("data");
        data.GetProperty("downloadTaskId").GetGuid().ShouldBe(key.Id);
        data.GetProperty("downloadStatus").GetString().ShouldBe(status.ToString());
        data.GetProperty("reason").GetString().ShouldBe(reason);
    }

    [Test]
    [Arguments("", "")]
    [Arguments("X-Integration-Secret", "")]
    [Arguments("", "unused")]
    public async Task ShouldOmitIncompleteHeadersFromProbesAndDelivery_WithoutAffectingOtherWebhooks(
        string name,
        string value
    )
    {
        // Arrange
        await SetupDatabase(68739);
        var db = IDbContext;
        var plain = new WebhookIntegration
        {
            Id = Guid.NewGuid(),
            DisplayName = "Plain",
            Enabled = true,
            Url = "https://receiver.test/plain",
            HeaderName = name,
            HeaderValue = value,
            DisabledEvents = [],
        };
        var authenticated = new WebhookIntegration
        {
            Id = Guid.NewGuid(),
            DisplayName = "Authenticated",
            Enabled = true,
            Url = "https://receiver.test/authenticated",
            HeaderName = "X-Integration-Secret",
            HeaderValue = "test",
            DisabledEvents = [],
        };
        db.WebhookNotificationIntegrations.AddRange(plain, authenticated);
        await db.SaveChangesAsync(CancellationToken);
        var receipts = Channel.CreateUnbounded<(HttpMethod Method, string Path, string? Secret, string? Body)>();
        using var receiver = new DelegateReceiver(
            async (request, token) =>
            {
                var secret = request.Headers.TryGetValues("X-Integration-Secret", out var values)
                    ? values.Single()
                    : null;
                var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(token);
                await receipts.Writer.WriteAsync(
                    (request.Method, request.RequestUri!.AbsolutePath, secret, body),
                    token
                );
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }
        );
        using var dispatcher = CreateDispatcher(new DispatchClock(), receiver);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(5));

        // Act
        await dispatcher.CheckDestinationsOnStartupAsync(deadline.Token);
        dispatcher.GetStartupCheck(plain).ShouldNotBeNull().Status.ShouldBe(TestConnectionStatus.Success);
        dispatcher.GetStartupCheck(authenticated).ShouldNotBeNull().Status.ShouldBe(TestConnectionStatus.Success);
        await dispatcher.SetupAsync(deadline.Token);
        dispatcher.TrackInstanceReady().ShouldBeTrue();
        var received = new Dictionary<(HttpMethod, string), (string? Secret, string? Body)>();
        for (var i = 0; i < 4; i++)
        {
            var request = await receipts.Reader.ReadAsync(deadline.Token);
            received.Add((request.Method, request.Path), (request.Secret, request.Body));
        }
        await dispatcher.StopAsync(CancellationToken);

        // Assert
        received[(HttpMethod.Head, "/plain")].ShouldBe((null, null));
        received[(HttpMethod.Head, "/authenticated")].ShouldBe(("test", null));
        var direct = received[(HttpMethod.Post, "/plain")];
        direct.Secret.ShouldBeNull();
        received[(HttpMethod.Post, "/authenticated")].ShouldBe(("test", direct.Body));
        using var json = JsonDocument.Parse(direct.Body.ShouldNotBeNull());
        json.RootElement.GetProperty("eventType").GetString().ShouldBe("instance.ready");
        json.RootElement.GetProperty("eventId").GetGuid().ShouldNotBe(Guid.Empty);
        receipts.Reader.TryRead(out _).ShouldBeFalse();
    }

    [Test]
    public async Task ShouldSendTheSameEnvelopeToIndependentWebhookAndAppriseDestinations()
    {
        // Arrange
        await SetupDatabase(68701, config => config.MovieDownloadTasksCount = 1);
        var db = IDbContext;
        db.WebhookNotificationIntegrations.Add(
            new WebhookIntegration
            {
                Id = Guid.NewGuid(),
                DisplayName = "Webhook",
                Enabled = true,
                Url = "https://receiver.test/automation",
                HeaderName = "X-Integration-Secret",
                HeaderValue = "Webhook",
                DisabledEvents = [NotificationEvent.DownloadPaused],
            }
        );
        db.AppriseNotificationIntegrations.Add(
            new AppriseIntegration
            {
                Id = Guid.NewGuid(),
                DisplayName = "Apprise",
                Enabled = true,
                Url = "https://receiver.test/automation",
                HeaderName = "X-Integration-Secret",
                HeaderValue = "Apprise",
                DisabledEvents = [NotificationEvent.DownloadFailed],
                ConfigId = "saved",
                Tag = "movies",
            }
        );
        await db.SaveChangesAsync(CancellationToken);
        using var receiver = new Receiver();
        using var dispatcher = CreateDispatcher(new DispatchClock(), receiver);
        var task = await db.DownloadTaskMovieFile.SingleAsync(CancellationToken);
        var taskId = task.Id;

        // Act
        await dispatcher.SetupAsync(CancellationToken);
        var admitted = await dispatcher.TrackDownloadCompletedAsync(
            taskId,
            task.ToKey().Type,
            4300L,
            "écran.mkv",
            "/movies/écran.mkv",
            4500L
        );
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(5));
        var first = await receiver.Requests.Reader.ReadAsync(deadline.Token);
        var second = await receiver.Requests.Reader.ReadAsync(deadline.Token);
        await dispatcher.StopAsync(CancellationToken);

        // Assert
        admitted.ShouldBeTrue();
        var requests = new[] { first, second }.ToDictionary(x => x.Path);
        var direct = requests["/automation"];
        var apprise = requests["/automation/notify/saved"];
        direct.Secret.ShouldBe("Webhook");
        apprise.Secret.ShouldBe("Apprise");
        apprise.ContentLength.ShouldBe(System.Text.Encoding.UTF8.GetByteCount(apprise.Body));
        using var wrapper = JsonDocument.Parse(apprise.Body);
        wrapper.RootElement.GetProperty("body").GetString().ShouldBe(direct.Body);
        wrapper.RootElement.GetProperty("type").GetString().ShouldBe("success");
        wrapper.RootElement.GetProperty("format").GetString().ShouldBe("text");
        wrapper.RootElement.GetProperty("tag").GetString().ShouldBe("movies");
        using var json = JsonDocument.Parse(direct.Body);
        json.RootElement.GetProperty("eventType").GetString().ShouldBe("download.completed");
        json.RootElement.GetProperty("eventId").GetGuid().ShouldNotBe(Guid.Empty);
        json.RootElement.GetProperty("schemaVersion").GetInt32().ShouldBe(1);
        json.RootElement.GetProperty("occurredAt").GetDateTime().ShouldBe(DateTime.UnixEpoch);
        var instance = json.RootElement.GetProperty("instance");
        var build = Mock.Container.Resolve<IAppBuildInfo>();
        var runtime = Mock.Container.Resolve<IAppRuntimeInfo>();
        instance.GetProperty("instanceRunId").GetGuid().ShouldBe(Guid.Parse(runtime.AppRunId));
        instance.GetProperty("version").GetString().ShouldBe(build.Version);
        instance.GetProperty("informationalVersion").GetString().ShouldBe(build.InformationalVersion);
        instance.GetProperty("runtimeMode").GetString().ShouldBe(build.RuntimeMode);
        instance.GetProperty("runtimeIdentifier").GetString().ShouldBe(build.RuntimeIdentifier);
        instance.GetProperty("environment").GetString().ShouldBe(runtime.DotnetEnvironment);
        var data = json.RootElement.GetProperty("data");
        data.GetProperty("downloadTaskId").GetGuid().ShouldBe(taskId);
        data.GetProperty("plexServerId").GetInt32().ShouldBe(task.PlexServerId);
        data.GetProperty("plexLibraryId").GetInt32().ShouldBe(task.PlexLibraryId);
        data.GetProperty("filePath").GetString().ShouldBe("/movies/écran.mkv");
        data.GetProperty("dataReceived").GetInt64().ShouldBe(4300);
        data.GetProperty("finalBytes").GetInt64().ShouldBe(4500);
        data.TryGetProperty("torrentCategory", out _).ShouldBeFalse();
    }

    [Test]
    [Arguments(PlexAccessState.Granted, "plex_access.server_granted")]
    [Arguments(PlexAccessState.Revoked, "plex_access.server_revoked")]
    public async Task ShouldSendOnlyMatchingServerRowsWithLibraryDetails(PlexAccessState state, string eventName)
    {
        // Arrange
        await SetupDatabase(68726);
        var db = IDbContext;
        db.WebhookNotificationIntegrations.Add(
            new WebhookIntegration
            {
                Id = Guid.NewGuid(),
                DisplayName = "Access reports",
                Enabled = true,
                Url = "https://receiver.test/access",
                HeaderName = "X-Integration-Secret",
                HeaderValue = "test",
                DisabledEvents =
                [
                    state == PlexAccessState.Granted
                        ? NotificationEvent.PlexAccessServerRevoked
                        : NotificationEvent.PlexAccessServerGranted,
                ],
            }
        );
        await db.SaveChangesAsync(CancellationToken);
        var serverReport = new RefreshPlexServerAccessRapport(991, "Account");
        var libraryReport = new PlexLibraryAccessRefreshResponse { Reports = [], OfflineServers = [] };
        foreach (var rowState in new[] { PlexAccessState.Granted, PlexAccessState.Updated, PlexAccessState.Revoked })
            serverReport.Access.Add(
                new RefreshPlexServerAccessRapportRow(rowState, (int)rowState, rowState.ToString())
            );
        foreach (var serverRow in serverReport.Access)
            libraryReport.Reports.Add(
                new PlexLibraryAccessRapport("Account", serverRow.PlexServerId, serverRow.PlexServerName)
                {
                    Data = [new PlexLibraryAccessRow(serverRow.State, serverRow.PlexServerId, 42, "Movies")],
                }
            );
        using var receiver = new Receiver();
        using var dispatcher = CreateDispatcher(new DispatchClock(), receiver);
        await dispatcher.SetupAsync(CancellationToken);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(5));

        // Act
        dispatcher.TrackPlexServerAccessChanged(serverReport, libraryReport);
        var request = await receiver.Requests.Reader.ReadAsync(deadline.Token);

        // Assert
        using var json = JsonDocument.Parse(request.Body);
        json.RootElement.GetProperty("eventType").GetString().ShouldBe(eventName);
        var data = json.RootElement.GetProperty("data");
        data.GetProperty("plexAccountId").GetInt32().ShouldBe(991);
        data.GetProperty("plexAccountName").GetString().ShouldBe("Account");
        var row = data.GetProperty("access").EnumerateArray().ShouldHaveSingleItem();
        row.GetProperty("plexServerId").GetInt32().ShouldBe((int)state);
        row.GetProperty("state").GetString().ShouldBe(state.ToString());
        row.GetProperty("plexServerName").GetString().ShouldBe(state.ToString());
        var library = row.GetProperty("libraryAccess").EnumerateArray().ShouldHaveSingleItem();
        library.GetProperty("plexLibraryId").GetInt32().ShouldBe(42);
        library.GetProperty("plexLibraryName").GetString().ShouldBe("Movies");
        library.GetProperty("state").GetString().ShouldBe(state.ToString());
        serverReport.Access.Count.ShouldBe(3);
    }

    [Test]
    public async Task ShouldPublishOnlyGrantedAndRevokedLibraryRowsFromRefreshReport()
    {
        // Arrange
        await SetupDatabase(68728, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 2;
        });
        var db = IDbContext;
        var account = await db.PlexAccounts.SingleAsync(CancellationToken);
        var libraries = await db.PlexLibraries.OrderBy(x => x.Id).Take(2).ToListAsync(CancellationToken);
        libraries.Count.ShouldBe(2);
        db.WebhookNotificationIntegrations.Add(
            new WebhookIntegration
            {
                Id = Guid.NewGuid(),
                DisplayName = "Library access",
                Enabled = true,
                Url = "https://receiver.test/library-access",
                HeaderName = "X-Integration-Secret",
                HeaderValue = "test",
                DisabledEvents = [],
            }
        );
        await db.SaveChangesAsync(CancellationToken);
        var report = new PlexLibraryAccessRefreshResponse
        {
            Reports =
            [
                new PlexLibraryAccessRapport("Account", libraries[0].PlexServerId, "Server")
                {
                    Data =
                    [
                        new PlexLibraryAccessRow(
                            PlexAccessState.Granted,
                            libraries[0].PlexServerId,
                            libraries[0].Id,
                            libraries[0].Name
                        ),
                        new PlexLibraryAccessRow(
                            PlexAccessState.Updated,
                            libraries[0].PlexServerId,
                            libraries[0].Id,
                            libraries[0].Name
                        ),
                        new PlexLibraryAccessRow(
                            PlexAccessState.Revoked,
                            libraries[1].PlexServerId,
                            libraries[1].Id,
                            libraries[1].Name
                        ),
                    ],
                },
            ],
            OfflineServers = [],
        };
        using var receiver = new Receiver();
        var clock = new DispatchClock();
        using var dispatcher = CreateDispatcher(clock, receiver);
        await dispatcher.SetupAsync(CancellationToken);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(5));

        // Act
        await dispatcher.TrackPlexLibraryAccessChangedAsync(account.Id, report);
        dispatcher.TrackInstanceReady().ShouldBeTrue();
        var first = await receiver.Requests.Reader.ReadAsync(deadline.Token);
        await clock.AdvanceToNextDelayAsync(deadline.Token);
        var second = await receiver.Requests.Reader.ReadAsync(deadline.Token);
        await clock.AdvanceToNextDelayAsync(deadline.Token);
        using var barrier = JsonDocument.Parse((await receiver.Requests.Reader.ReadAsync(deadline.Token)).Body);

        // Assert
        var payloads = new[] { first, second }
            .Select(request =>
            {
                using var json = JsonDocument.Parse(request.Body);
                var data = json.RootElement.GetProperty("data");
                return (
                    Event: json.RootElement.GetProperty("eventType").GetString(),
                    AccountId: data.GetProperty("accountId").GetInt32(),
                    LibraryId: data.GetProperty("plexLibraryId").GetInt32()
                );
            })
            .OrderBy(x => x.LibraryId)
            .ToArray();
        payloads.ShouldBe([
            ("plex_access.library_granted", account.Id, libraries[0].Id),
            ("plex_access.library_revoked", account.Id, libraries[1].Id),
        ]);
        barrier.RootElement.GetProperty("eventType").GetString().ShouldBe("instance.ready");
    }

    [Test]
    [Arguments(
        true,
        TestConnectionStatus.Success,
        200,
        TestConnectionStatus.ConnectionFailed,
        null,
        "sonarr.unreachable"
    )]
    [Arguments(
        false,
        TestConnectionStatus.ConnectionFailed,
        null,
        TestConnectionStatus.InvalidApiKey,
        401,
        "radarr.reachable"
    )]
    [Arguments(
        true,
        TestConnectionStatus.Success,
        200,
        TestConnectionStatus.ConnectionFailed,
        403,
        "sonarr.credentials_rejected"
    )]
    [Arguments(
        false,
        TestConnectionStatus.InvalidApiKey,
        401,
        TestConnectionStatus.Success,
        200,
        "radarr.credentials_restored"
    )]
    [Arguments(true, TestConnectionStatus.Success, 200, TestConnectionStatus.ConnectionFailed, 503, null)]
    [Arguments(false, TestConnectionStatus.Unknown, null, TestConnectionStatus.Success, 200, null)]
    public async Task ShouldPublishOnlyProvenArrHealthTransitions(
        bool sonarr,
        TestConnectionStatus previousStatus,
        int? previousCode,
        TestConnectionStatus currentStatus,
        int? currentCode,
        string? expectedEvent
    )
    {
        // Arrange
        await SetupDatabase(68729);
        var db = IDbContext;
        var integrationId = Guid.NewGuid();
        const string displayName = "Arr health fixture";
        if (sonarr)
            db.SonarrIntegrations.Add(
                new SonarrIntegration
                {
                    Id = integrationId,
                    DisplayName = displayName,
                    BaseUrl = "http://sonarr.test",
                    SonarrApiKey = "test-key",
                    Category = "series",
                    DownloadFolderId = FolderTypeDefaults.DefaultDownloadFolderId,
                    ProvisioningState = IntegrationProvisioningState.Configured,
                    QBittorrentApiKey = "qbt_23456789ABCDEFGHIJKLMNPQ",
                    TorznabApiKey = "0123456789abcdef0123456789abcdef",
                }
            );
        else
            db.RadarrIntegrations.Add(
                new RadarrIntegration
                {
                    Id = integrationId,
                    DisplayName = displayName,
                    BaseUrl = "http://radarr.test",
                    RadarrApiKey = "test-key",
                    Category = "movies",
                    DownloadFolderId = FolderTypeDefaults.DefaultDownloadFolderId,
                    ProvisioningState = IntegrationProvisioningState.Configured,
                    QBittorrentApiKey = "qbt_23456789ABCDEFGHIJKLMNPQ",
                    TorznabApiKey = "0123456789abcdef0123456789abcdef",
                }
            );
        db.WebhookNotificationIntegrations.Add(
            new WebhookIntegration
            {
                Id = Guid.NewGuid(),
                DisplayName = "Arr receiver",
                Enabled = true,
                Url = "https://receiver.test/arr",
                HeaderName = "X-Integration-Secret",
                HeaderValue = "test",
                DisabledEvents = [],
            }
        );
        await db.SaveChangesAsync(CancellationToken);
        using var receiver = new Receiver();
        var clock = new DispatchClock();
        using var dispatcher = CreateDispatcher(clock, receiver);
        await dispatcher.SetupAsync(CancellationToken);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(5));
        var current = new TestConnectionResult
        {
            Status = currentStatus,
            HttpStatusCode = currentCode,
            TestedAt = DateTime.UnixEpoch,
        };

        // Act
        if (sonarr)
            dispatcher.TrackSonarrHealthChanged(integrationId, displayName, previousStatus, previousCode, current);
        else
            dispatcher.TrackRadarrHealthChanged(integrationId, displayName, previousStatus, previousCode, current);
        dispatcher.TrackInstanceReady();

        // Assert: the barrier also catches unexpected extra events ahead of it.
        var receipt = await receiver.Requests.Reader.ReadAsync(deadline.Token);
        if (expectedEvent is not null)
        {
            using var envelope = JsonDocument.Parse(receipt.Body);
            envelope.RootElement.GetProperty("eventType").GetString().ShouldBe(expectedEvent);
            var data = envelope.RootElement.GetProperty("data");
            data.GetProperty("integrationId").GetGuid().ShouldBe(integrationId);
            data.GetProperty("displayName").GetString().ShouldBe(displayName);
            await clock.AdvanceToNextDelayAsync(deadline.Token);
            receipt = await receiver.Requests.Reader.ReadAsync(deadline.Token);
        }
        using var barrier = JsonDocument.Parse(receipt.Body);
        barrier.RootElement.GetProperty("eventType").GetString().ShouldBe("instance.ready");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldNotSendServerEventsForEmptyOrUpdatedOnlyReports(bool updated)
    {
        // Arrange
        await SetupDatabase(68727);
        var db = IDbContext;
        db.WebhookNotificationIntegrations.Add(
            new WebhookIntegration
            {
                Id = Guid.NewGuid(),
                DisplayName = "Access reports",
                Enabled = true,
                Url = "https://receiver.test/access",
                HeaderName = "X-Integration-Secret",
                HeaderValue = "test",
                DisabledEvents = [],
            }
        );
        await db.SaveChangesAsync(CancellationToken);
        var serverReport = new RefreshPlexServerAccessRapport(991, "Account");
        if (updated)
            serverReport.Access.Add(new RefreshPlexServerAccessRapportRow(PlexAccessState.Updated, 12, "Existing"));
        var libraryReport = new PlexLibraryAccessRefreshResponse { Reports = [], OfflineServers = [] };
        using var receiver = new Receiver();
        using var dispatcher = CreateDispatcher(new DispatchClock(), receiver);
        await dispatcher.SetupAsync(CancellationToken);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(5));

        // Act
        dispatcher.TrackPlexServerAccessChanged(serverReport, libraryReport);
        dispatcher.TrackInstanceReady();
        var request = await receiver.Requests.Reader.ReadAsync(deadline.Token);

        // Assert
        using var json = JsonDocument.Parse(request.Body);
        json.RootElement.GetProperty("eventType").GetString().ShouldBe("instance.ready");
    }

    [Test]
    public async Task ShouldSendRejectedCredentialsEventWithAccountIdentityWithoutDatabaseLookup()
    {
        // Arrange
        await SetupDatabase(68728);
        var db = IDbContext;
        db.WebhookNotificationIntegrations.Add(
            new WebhookIntegration
            {
                Id = Guid.NewGuid(),
                DisplayName = "Account health",
                Enabled = true,
                Url = "https://receiver.test/account",
                HeaderName = "X-Integration-Secret",
                HeaderValue = "test",
                DisabledEvents = [],
            }
        );
        await db.SaveChangesAsync(CancellationToken);
        using var receiver = new Receiver();
        using var dispatcher = CreateDispatcher(new DispatchClock(), receiver);
        await dispatcher.SetupAsync(CancellationToken);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(5));

        // Act
        dispatcher.TrackPlexAccountCredentialsRejected(991, "Account");
        var request = await receiver.Requests.Reader.ReadAsync(deadline.Token);

        // Assert
        using var json = JsonDocument.Parse(request.Body);
        json.RootElement.GetProperty("eventType").GetString().ShouldBe("plex_account.credentials_rejected");
        var data = json.RootElement.GetProperty("data");
        data.GetProperty("accountId").GetInt32().ShouldBe(991);
        data.GetProperty("accountDisplayName").GetString().ShouldBe("Account");
    }

    [Test]
    [Arguments(PlexMediaType.Movie)]
    [Arguments(PlexMediaType.TvShow)]
    [Arguments(PlexMediaType.MusicArtist)]
    [Arguments(PlexMediaType.PhotoAlbum)]
    [Arguments(PlexMediaType.OtherVideos)]
    public async Task ShouldSendLibraryMediaReportWithoutEnrichment(PlexMediaType type)
    {
        // Arrange
        await SetupDatabase(68725);
        var db = IDbContext;
        db.WebhookNotificationIntegrations.Add(
            new WebhookIntegration
            {
                Id = Guid.NewGuid(),
                DisplayName = "Media changes",
                Enabled = true,
                Url = "https://receiver.test/library-media-changed",
                HeaderName = "X-Integration-Secret",
                HeaderValue = "media-changed",
                DisabledEvents = [],
            }
        );
        await db.SaveChangesAsync(CancellationToken);
        using var receiver = new Receiver();
        using var dispatcher = CreateDispatcher(new DispatchClock(), receiver);
        await dispatcher.SetupAsync(CancellationToken);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(5));
        var expectedJson = type switch
        {
            PlexMediaType.Movie => """{"createdMovies":2,"updatedMovies":3,"deletedMovies":4,"unchangedMovies":0}""",
            PlexMediaType.TvShow =>
                """{"createdTvShows":2,"updatedTvShows":0,"deletedTvShows":0,"unchangedTvShows":0,"createdSeasons":3,"updatedSeasons":0,"deletedSeasons":0,"unchangedSeasons":0,"createdEpisodes":4,"updatedEpisodes":0,"deletedEpisodes":0,"unchangedEpisodes":0}""",
            PlexMediaType.MusicArtist =>
                """{"createdArtists":2,"updatedArtists":0,"deletedArtists":0,"unchangedArtists":0,"createdAlbums":3,"updatedAlbums":0,"deletedAlbums":0,"unchangedAlbums":0,"createdTracks":4,"updatedTracks":0,"deletedTracks":0,"unchangedTracks":0,"changedItemCount":9}""",
            PlexMediaType.PhotoAlbum =>
                """{"createdPhotoAlbums":2,"updatedPhotoAlbums":0,"deletedPhotoAlbums":0,"unchangedPhotoAlbums":0,"createdPhotos":3,"updatedPhotos":0,"deletedPhotos":4,"unchangedPhotos":0,"changedItemCount":9}""",
            _ =>
                """{"createdOtherVideos":2,"updatedOtherVideos":3,"deletedOtherVideos":4,"unchangedOtherVideos":0,"changedItemCount":9}""",
        };

        // Act
        var admitted = type switch
        {
            PlexMediaType.Movie => dispatcher.TrackLibraryMediaChanged(
                new CrudMoviesReport
                {
                    CreatedMovies = 2,
                    UpdatedMovies = 3,
                    DeletedMovies = 4,
                }
            ),
            PlexMediaType.TvShow => dispatcher.TrackLibraryMediaChanged(
                new BulkInsertTvShowsRapport
                {
                    CreatedTvShows = 2,
                    CreatedSeasons = 3,
                    CreatedEpisodes = 4,
                }
            ),
            PlexMediaType.MusicArtist => dispatcher.TrackLibraryMediaChanged(
                new CrudMusicReport
                {
                    CreatedArtists = 2,
                    CreatedAlbums = 3,
                    CreatedTracks = 4,
                }
            ),
            PlexMediaType.PhotoAlbum => dispatcher.TrackLibraryMediaChanged(
                new CrudPhotosReport
                {
                    CreatedPhotoAlbums = 2,
                    CreatedPhotos = 3,
                    DeletedPhotos = 4,
                }
            ),
            _ => dispatcher.TrackLibraryMediaChanged(
                new CrudOtherVideosReport
                {
                    CreatedOtherVideos = 2,
                    UpdatedOtherVideos = 3,
                    DeletedOtherVideos = 4,
                }
            ),
        };
        var request = await receiver.Requests.Reader.ReadAsync(deadline.Token);

        // Assert
        admitted.ShouldBeTrue();
        request.Path.ShouldBe("/library-media-changed");
        using var envelope = JsonDocument.Parse(request.Body);
        envelope.RootElement.GetProperty("eventType").GetString().ShouldBe("library_media.changed");
        var data = envelope.RootElement.GetProperty("data");
        envelope.RootElement.GetProperty("schemaVersion").GetInt32().ShouldBe(1);
        data.Deserialize<Dictionary<string, int>>()
            .ShouldBe(JsonSerializer.Deserialize<Dictionary<string, int>>(expectedJson));
    }

    [Test]
    [Arguments(false, null, null, "storage_health.destination_missing", false)]
    [Arguments(true, null, null, "storage_health.destination_found", false)]
    [Arguments(true, 0L, 0L, "storage_health.destination_found", false)]
    [Arguments(true, 10L, 100L, "storage_health.destination_found", true)]
    [Arguments(true, 11L, 100L, "storage_health.destination_found", false)]
    public async Task ShouldRouteStorageEventsFromObservedFacts(
        bool exists,
        long? freeBytes,
        long? totalBytes,
        string expectedEvent,
        bool low
    )
    {
        // Arrange
        await SetupDatabase(68730);
        var db = IDbContext;
        var folder = await db.FolderPaths.OrderBy(x => x.Id).FirstAsync(CancellationToken);
        db.WebhookNotificationIntegrations.Add(
            new WebhookIntegration
            {
                Id = Guid.NewGuid(),
                DisplayName = "Storage",
                Enabled = true,
                Url = "https://receiver.test/storage",
                HeaderName = "X-Integration-Secret",
                HeaderValue = "test",
                DisabledEvents = [],
            }
        );
        await db.SaveChangesAsync(CancellationToken);
        using var receiver = new Receiver();
        var clock = new DispatchClock();
        using var dispatcher = CreateDispatcher(clock, receiver);
        await dispatcher.SetupAsync(CancellationToken);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(5));

        // Act
        var observation = new FolderPathStorageObservation(
            folder,
            exists,
            freeBytes,
            totalBytes,
            exists ? FolderPathHealth.Writable : FolderPathHealth.Missing
        );
        (await dispatcher.TrackStorageObservationAsync(observation)).ShouldBeTrue();
        for (var repeat = 0; repeat < 40; repeat++)
            (await dispatcher.TrackStorageObservationAsync(observation)).ShouldBeFalse();
        dispatcher.TrackInstanceReady();

        // Assert
        var receipt = await receiver.Requests.Reader.ReadAsync(deadline.Token);
        using var first = JsonDocument.Parse(receipt.Body);
        first.RootElement.GetProperty("eventType").GetString().ShouldBe(expectedEvent);
        first.RootElement.GetProperty("data").GetProperty("folderPathId").GetInt32().ShouldBe(folder.Id);
        await clock.AdvanceToNextDelayAsync(deadline.Token);
        receipt = await receiver.Requests.Reader.ReadAsync(deadline.Token);
        if (low)
        {
            using var warning = JsonDocument.Parse(receipt.Body);
            warning.RootElement.GetProperty("eventType").GetString().ShouldBe("storage_health.space_low");
            var data = warning.RootElement.GetProperty("data");
            data.GetProperty("freePercent").GetDouble().ShouldBe(10);
            data.GetProperty("thresholdPercent").GetInt32().ShouldBe(10);
            await clock.AdvanceToNextDelayAsync(deadline.Token);
            receipt = await receiver.Requests.Reader.ReadAsync(deadline.Token);
        }
        using var barrier = JsonDocument.Parse(receipt.Body);
        barrier.RootElement.GetProperty("eventType").GetString().ShouldBe("instance.ready");

        clock.AdvanceTimestamp(TimeSpan.FromMinutes(1));
        (await dispatcher.TrackStorageObservationAsync(observation)).ShouldBeTrue();
    }

    [Test]
    public async Task ShouldRejectEventsWhenIngressIsFullOrClosed()
    {
        // Arrange
        using var receiver = new Receiver();
        using var dispatcher = CreateDispatcher(new DispatchClock(), receiver);

        // Act
        var admitted = Enumerable.Range(0, 257).Select(_ => dispatcher.TrackInstanceReady()).ToArray();
        await dispatcher.StopAsync(CancellationToken);
        var afterShutdown = dispatcher.TrackInstanceReady();

        // Assert
        admitted.ShouldBe(Enumerable.Repeat(true, 256).Append(false));
        afterShutdown.ShouldBeFalse();
    }

    [Test]
    public async Task ShouldPaceOneDestinationWithoutDelayingAnother_WhenItsPendingQueueOverflows()
    {
        // Arrange
        await SetupDatabase(68702);
        var slow = Guid.NewGuid();
        var healthy = Guid.NewGuid();
        var db = IDbContext;
        db.WebhookNotificationIntegrations.AddRange(
            new WebhookIntegration
            {
                Id = slow,
                DisplayName = "slow",
                Enabled = true,
                Url = "https://receiver.test/slow",
                HeaderName = null,
                HeaderValue = null,
                DisabledEvents = [NotificationEvent.StorageDestinationMissing],
            },
            new WebhookIntegration
            {
                Id = healthy,
                DisplayName = "healthy",
                Enabled = true,
                Url = "https://receiver.test/healthy",
                HeaderName = null,
                HeaderValue = null,
                DisabledEvents = [NotificationEvent.StorageDestinationFound],
            }
        );
        var folders = Enumerable
            .Range(0, 36)
            .Select(sequence => new FolderPath(FolderType.MovieFolder, $"Folder {sequence}", $"/movies/{sequence}"))
            .ToArray();
        db.FolderPaths.AddRange(folders);
        await db.SaveChangesAsync(CancellationToken);
        var clock = new DispatchClock();
        using var receiver = new PacedReceiver(clock, folders[0].Id, folders[34].Id);
        using var dispatcher = CreateDispatcher(clock, receiver);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(8));

        // Act
        await dispatcher.SetupAsync(CancellationToken);
        (
            await dispatcher.TrackStorageObservationAsync(new(folders[0], true, null, null, FolderPathHealth.Writable))
        ).ShouldBeTrue();
        var first = await receiver.Requests.Reader.ReadAsync(deadline.Token);
        for (var sequence = 1; sequence <= 33; sequence++)
            (
                await dispatcher.TrackStorageObservationAsync(
                    new(folders[sequence], true, null, null, FolderPathHealth.Writable)
                )
            ).ShouldBeTrue();
        (
            await dispatcher.TrackStorageObservationAsync(new(folders[34], false, null, null, FolderPathHealth.Missing))
        ).ShouldBeTrue();
        var independent = await receiver.Requests.Reader.ReadAsync(deadline.Token);
        receiver.ReleaseSlow.TrySetResult();
        List<(string Path, int Sequence, long StartedAt)> remaining = [];
        for (var i = 0; i < 32; i++)
        {
            await clock.AdvanceToNextDelayAsync(deadline.Token);
            remaining.Add(await receiver.Requests.Reader.ReadAsync(deadline.Token));
        }
        await clock.AdvanceToNextDelayAsync(deadline.Token);
        receiver.ReleaseHealthy.TrySetResult();
        (
            await dispatcher.TrackStorageObservationAsync(new(folders[35], false, null, null, FolderPathHealth.Missing))
        ).ShouldBeTrue();

        // Assert
        first.ShouldBe(("/slow", folders[0].Id, 0L));
        independent.ShouldBe(("/healthy", folders[34].Id, 0L));
        remaining.ShouldBe(Enumerable.Range(1, 32).Select(i => ("/slow", folders[i].Id, i * TimeSpan.TicksPerSecond)));
        (await receiver.Requests.Reader.ReadAsync(deadline.Token)).ShouldBe(
            ("/healthy", folders[35].Id, 33L * TimeSpan.TicksPerSecond)
        );
    }

    [Test]
    public async Task ShouldDeliverChangedSyncCountsInOrder_WhenUpdatesShareADestination()
    {
        // Arrange
        await SetupDatabase(68724, config => config.PlexMovieLibraryCount = 1);
        var libraryId = await IDbContext.PlexLibraries.Select(x => x.Id).FirstAsync(CancellationToken);
        var db = IDbContext;
        db.WebhookNotificationIntegrations.Add(
            new WebhookIntegration
            {
                Id = Guid.NewGuid(),
                DisplayName = "Sync updates",
                Enabled = true,
                Url = "https://receiver.test/sync",
                HeaderName = "X-Integration-Secret",
                HeaderValue = "test",
                DisabledEvents = [],
            }
        );
        await db.SaveChangesAsync(CancellationToken);
        var clock = new DispatchClock();
        using var receiver = new Receiver();
        using var dispatcher = CreateDispatcher(clock, receiver);
        await dispatcher.SetupAsync(CancellationToken);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(5));
        var item = new LibraryProgressItem
        {
            MediaType = PlexMediaType.Movie,
            Received = 1,
            Total = -1,
            TimeRemaining = TimeSpan.Zero,
        };
        var first = new LibraryProgress
        {
            PlexLibraryId = libraryId,
            PlexLibraryType = PlexMediaType.Movie,
            Items = [item],
        };
        var second = first with { Items = [item with { Received = 2 }] };

        // Act
        (await dispatcher.TrackLibrarySyncUpdateAsync(first)).ShouldBeTrue();
        (await dispatcher.TrackLibrarySyncUpdateAsync(second)).ShouldBeFalse();
        using var firstDelivery = JsonDocument.Parse((await receiver.Requests.Reader.ReadAsync(deadline.Token)).Body);
        await clock.AdvanceToNextDelayAsync(deadline.Token);
        (await dispatcher.TrackLibrarySyncUpdateAsync(first)).ShouldBeFalse();
        (await dispatcher.TrackLibrarySyncUpdateAsync(second)).ShouldBeTrue();
        using var secondDelivery = JsonDocument.Parse((await receiver.Requests.Reader.ReadAsync(deadline.Token)).Body);

        // Assert
        var data = firstDelivery.RootElement.GetProperty("data");
        data.GetProperty("received").GetInt32().ShouldBe(1);
        data.TryGetProperty("total", out _).ShouldBeFalse();
        data.TryGetProperty("percentage", out _).ShouldBeFalse();
        var media = data.GetProperty("items")[0];
        media.TryGetProperty("total", out _).ShouldBeFalse();
        media.TryGetProperty("percentage", out _).ShouldBeFalse();
        secondDelivery.RootElement.GetProperty("data").GetProperty("received").GetInt32().ShouldBe(2);
    }

    private NotificationDispatcher CreateDispatcher(
        TimeProvider clock,
        HttpMessageHandler receiver,
        IReaparrDbContextFactory? dbContextFactory = null
    )
    {
        var factory = new Mock<IHttpClientFactory>(MockBehavior.Strict);
        factory
            .Setup(x => x.CreateClient(HttpClientModule.NotificationClientName))
            .Returns(() => new HttpClient(receiver, disposeHandler: false));
        return new NotificationDispatcher(
            Mock.Container.Resolve<ILogger>(),
            dbContextFactory ?? Mock.Container.Resolve<IReaparrDbContextFactory>(),
            clock,
            factory.Object,
            Mock.Container.Resolve<IAppBuildInfo>(),
            Mock.Container.Resolve<IAppRuntimeInfo>(),
            Mock.Container.Resolve<ITelemetry>()
        );
    }

    private sealed class FailingOnceDbContextFactory : IReaparrDbContextFactory
    {
        private readonly IReaparrDbContextFactory _inner;
        private int _calls;

        public FailingOnceDbContextFactory(IReaparrDbContextFactory inner)
        {
            _inner = inner;
        }

        public Task<IReaparrDbContext> CreateAsync()
        {
            if (Interlocked.Increment(ref _calls) == 1)
                throw new InvalidOperationException("destination lookup failed");
            return _inner.CreateAsync();
        }

        public IReaparrDbContext Create() => _inner.Create();
    }

    private sealed class PacedReceiver : HttpMessageHandler
    {
        private readonly TimeProvider _clock;
        private readonly int _slowId;
        private readonly int _healthyId;

        public PacedReceiver(TimeProvider clock, int slowId, int healthyId)
        {
            _clock = clock;
            _slowId = slowId;
            _healthyId = healthyId;
        }

        public TaskCompletionSource ReleaseSlow { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseHealthy { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Channel<(string Path, int Sequence, long StartedAt)> Requests { get; } =
            Channel.CreateUnbounded<(string, int, long)>();

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            using var document = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            var sequence = document.RootElement.GetProperty("data").GetProperty("folderPathId").GetInt32();
            var path = request.RequestUri!.AbsolutePath;
            await Requests.Writer.WriteAsync((path, sequence, _clock.GetTimestamp()), cancellationToken);
            if (sequence == _slowId)
                await ReleaseSlow.Task.WaitAsync(cancellationToken);
            if (sequence == _healthyId)
                await ReleaseHealthy.Task.WaitAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }
    }

    private sealed class DispatchClock : TimeProvider
    {
        private readonly Channel<(TimeSpan Delay, TimerCallback Callback, object? State)> _delays =
            Channel.CreateUnbounded<(TimeSpan, TimerCallback, object?)>();
        private long _timestamp;

        public override long GetTimestamp() => Interlocked.Read(ref _timestamp);

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            _delays.Writer.TryWrite((dueTime, callback, state));
            return base.CreateTimer(callback, state, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }

        public async Task AdvanceToNextDelayAsync(CancellationToken ct)
        {
            var (delay, callback, state) = await _delays.Reader.ReadAsync(ct);
            Interlocked.Add(ref _timestamp, delay.Ticks);
            callback(state);
        }

        public void AdvanceTimestamp(TimeSpan delay) => Interlocked.Add(ref _timestamp, delay.Ticks);
    }

    private sealed class Receiver : HttpMessageHandler
    {
        public bool FailNextRequest { get; set; }

        public Channel<(string Path, string Secret, string Body, long? ContentLength)> Requests { get; } =
            Channel.CreateUnbounded<(string, string, string, long?)>();

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            var contentLength = request.Content!.Headers.ContentLength;
            await Requests.Writer.WriteAsync(
                (
                    request.RequestUri!.AbsolutePath,
                    request.Headers.GetValues("X-Integration-Secret").Single(),
                    await request.Content!.ReadAsStringAsync(cancellationToken),
                    contentLength
                ),
                cancellationToken
            );
            if (FailNextRequest)
            {
                FailNextRequest = false;
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            }
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }
    }
}
