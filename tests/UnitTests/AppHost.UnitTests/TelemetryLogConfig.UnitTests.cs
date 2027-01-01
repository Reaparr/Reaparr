using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Autofac;
using Autofac.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using OpenTelemetry.Instrumentation.AspNetCore;
using OpenTelemetry.Instrumentation.Http;
using OpenTelemetry.Trace;
using PostHog;
using PostHog.Config;
using Reaparr.Application;
using Reaparr.Application.Contracts;
using Reaparr.Data.Contracts;
using Reaparr.Environment;
using Reaparr.Identity.Contracts;
using Reaparr.PublicAPI;
using Reaparr.Settings.Contracts;
using Serilog.Events;
using Serilog.Sinks.TestCorrelator;

namespace Reaparr.AppHost.UnitTests;

// Native OTel instrumentation is process-wide; isolate the collector/provider pairs.
[NotInParallel(nameof(TelemetryLogConfigUnitTests))]
public class TelemetryLogConfigUnitTests : BaseUnitTest
{
    private const string IDENTITY = "0e3a7eb1-2e25-4b37-af7f-e58263f1742c";
    private const string SESSION = "0197af2c-8533-71b3-a351-80da30db084a";
    private const string PROJECT_TOKEN = "phc_loopback_test";
    private const string PROBE_PATH = "/telemetry-native-probe";
    private const string LOG_SECRET = "intentional-operational-log-secret";
    private const string FAILURE_PATH = "/telemetry-native-failure";
    private const string EXCEPTION_SECRET = "accepted-original-exception-text";

    [Test]
    public void ShouldShareApplicationId_WhenStartupAndContainerCreateSeparateRuntimeInstances()
    {
        // Arrange
        var startup = new AppRuntimeInfo();

        // Act
        var runtime = new AppRuntimeInfo();

        // Assert
        Guid.ParseExact(startup.AppRunId, "N").ShouldNotBe(Guid.Empty);
        runtime.AppRunId.ShouldBe(startup.AppRunId);
    }

    [Test]
    public void ShouldResolveOneDisabledPostHogClient_WhenAutofacBuildsApplicationContainer()
    {
        // Arrange
        var loggerFactory = new Mock<ILoggerFactory>(MockBehavior.Strict);
        loggerFactory
            .Setup(x =>
                x.CreateLogger(It.Is<string>(category => !category.StartsWith("PostHog", StringComparison.Ordinal)))
            )
            .Returns(NullLogger.Instance);
        loggerFactory.Setup(x => x.Dispose());
        var services = new ServiceCollection();
        services.AddSingleton(loggerFactory.Object);
        services.AddOptions<PostHogOptions>().Configure(options => options.Disabled = true);
        services.AddPostHog();

        using var container = BuildPostHogContainer(services);

        // Act
        var client = container.Resolve<IPostHogClient>();
        var secondClient = container.Resolve<IPostHogClient>();
        var accepted = client.Capture(IDENTITY, nameof(TelemetryEvent.NotificationsCleared), null, null, null);

        // Assert
        client.ShouldBeOfType<PostHogClient>();
        client.ShouldBeSameAs(secondClient);
        accepted.ShouldBeFalse();
        loggerFactory.Verify(
            x => x.CreateLogger(It.Is<string>(category => category.StartsWith("PostHog", StringComparison.Ordinal))),
            Times.Never()
        );
    }

    [Test]
    [Arguments(true, true)]
    [Arguments(true, false)]
    [Arguments(false, true)]
    public async Task ShouldExportStartupFailureOnlyWithLoadedConsent_WhenInitializationFailsBeforeHostStarts(
        bool configLoaded,
        bool reportingEnabled
    )
    {
        // Arrange
        var traces = new ConcurrentQueue<byte[]>();
        var receiverBuilder = WebApplication.CreateSlimBuilder();
        receiverBuilder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var receiver = receiverBuilder.Build();
        receiver.MapPost(TelemetryProtocol.TracesPath, async context =>
        {
            using var body = new MemoryStream();
            await context.Request.Body.CopyToAsync(body, context.RequestAborted);
            traces.Enqueue(body.ToArray());
            context.Response.ContentType = "application/x-protobuf";
        });
        await receiver.StartAsync(CancellationToken);
        var build = new MockAppBuildInfo
        {
            TelemetryHost = receiver.Urls.Single(),
            TelemetryProjectToken = PROJECT_TOKEN,
        };
        var runtime = new MockAppRuntimeInfo();
        var builder = WebApplication.CreateSlimBuilder();
        builder.Host.UseServiceProviderFactory(new AutofacServiceProviderFactory());
        builder.Services.ConfigureTelemetry(build, runtime);
        builder.Services.Configure<AspNetCoreTraceInstrumentationOptions>(options => options.Filter = _ => false);
        builder.Services.AddSingleton(_ => new ActivitySource(TelemetryProtocol.ActivitySourceName));
        var settings = new UserSettings();
        var user = new Mock<IUserService>(MockBehavior.Strict);
        builder.Services.AddSingleton<IAppBuildInfo>(build);
        builder.Services.AddSingleton<IAppRuntimeInfo>(runtime);
        builder.Services.AddSingleton<IUserSettings>(settings);
        builder.Services.AddSingleton(user.Object);
        builder.Services.AddSingleton<ITelemetry, Telemetry>();
        var config = new Mock<IConfigManager>(MockBehavior.Strict);
        var database = new Mock<IReaparrDbContextManager>(MockBehavior.Strict);
        builder.Services.AddSingleton(config.Object);
        builder.Services.AddSingleton(database.Object);
        await using var app = builder.Build();
        using var capture = TestCorrelator.CreateContext();
        var failure = new UnauthorizedAccessException("recovery denied");
        Activity? startup = null;
        config
            .Setup(x => x.Setup())
            .Returns(() =>
            {
                startup = Activity.Current;
                if (!configLoaded)
                    return Result.Fail(new ExceptionalError(failure));
                settings.GeneralSettings.ShareUsageAndErrorReports = reportingEnabled;
                return Result.Ok();
            })
            .Verifiable(Times.Once());
        database
            .Setup(x => x.SetupAsync())
            .Returns(async () =>
            {
                await Task.Yield();
                return Result.Fail(new ExceptionalError(failure));
            })
            .Verifiable(configLoaded ? Times.Once() : Times.Never());

        // Act
        var result = await Program.RunApplicationAsync(app, build, runtime, CancellationToken);

        // Assert before disposing the host: a fatal process exit cannot rely on its shutdown hooks.
        result.IsFailed.ShouldBeTrue();
        result.Errors.Single().ShouldBeOfType<ExceptionalError>().Exception.ShouldBeSameAs(failure);
        var span = startup.ShouldNotBeNull();
        span.OperationName.ShouldBe(nameof(TelemetryActivity.Startup));
        span.Status.ShouldBe(ActivityStatusCode.Error);
        Activity.Current.ShouldNotBeSameAs(span);
        var fatal = TestCorrelator.GetLogEventsFromContextId(capture.Id).Single(entry => entry.Exception == failure);
        fatal.Level.ShouldBe(LogEventLevel.Fatal);
        fatal.TraceId.ShouldBe(span.TraceId);
        fatal.SpanId.ShouldBe(span.SpanId);
        fatal.Properties.ShouldNotContainKey(TelemetryProtocol.SessionIdTag);
        fatal.Properties.ShouldNotContainKey(TelemetryProtocol.DistinctIdTag);
        if (configLoaded && reportingEnabled)
        {
            var payload = traces.Single(body =>
                body.AsSpan().IndexOf(Convert.FromHexString(span.SpanId.ToHexString())) >= 0
            );
            payload.AsSpan().IndexOf(Convert.FromHexString(span.TraceId.ToHexString())).ShouldBeGreaterThanOrEqualTo(0);
        }
        else
            traces.ShouldBeEmpty();
        user.Verify(x => x.GetTelemetryId(), Times.Never());
        config.Verify();
        database.Verify();
        await receiver.StopAsync(CancellationToken);
    }

    [Test]
    public async Task ShouldExportOnlySlowOrFailedRoutineRequestsAndKeepManualAndOrdinaryRequests()
    {
        // Arrange
        var traces = new ConcurrentQueue<byte[]>();
        var receiverBuilder = WebApplication.CreateSlimBuilder();
        receiverBuilder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var receiver = receiverBuilder.Build();
        receiver.MapPost(TelemetryProtocol.TracesPath, async context =>
        {
            using var body = new MemoryStream();
            await context.Request.Body.CopyToAsync(body, context.RequestAborted);
            traces.Enqueue(body.ToArray());
            context.Response.ContentType = "application/x-protobuf";
        });
        await receiver.StartAsync(CancellationToken);

        var build = new MockAppBuildInfo
        {
            TelemetryHost = receiver.Urls.Single(),
            TelemetryProjectToken = PROJECT_TOKEN,
        };
        var services = new ServiceCollection();
        services.AddLogging();
        services.ConfigureTelemetry(build, new MockAppRuntimeInfo());
        services.Configure<AspNetCoreTraceInstrumentationOptions>(options =>
            options.Filter = context => context.Request.Path != TelemetryProtocol.TracesPath
        );
        services.Configure<HttpClientTraceInstrumentationOptions>(options =>
            options.EnrichWithHttpRequestMessage = (activity, request) =>
            {
                if (
                    request.RequestUri?.AbsolutePath == "/identity"
                    && request.Headers.TryGetValues("X-Probe", out var probes)
                )
                {
                    activity.SetTag("test.client", probes.Single());
                    activity.SetEndTime(activity.StartTimeUtc.AddMilliseconds(10));
                }
            }
        );
        await using var provider = services.BuildServiceProvider();
        var tracer = provider.GetRequiredService<TracerProvider>();
        using var source = new ActivitySource(TelemetryProtocol.ActivitySourceName);
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var app = builder.Build();
        const string pollingRoute = PublicApiRoutes.DownloadClient + "/torrents/info";
        app.MapGet(pollingRoute, Respond);
        app.MapGet(PROBE_PATH, Respond);
        app.MapGet("/api/PlexAccount/{id}", Respond);
        app.MapGet("/media/{title}", Respond);
        app.MapGet("/identity", Respond);
        await app.StartAsync(CancellationToken);
        using var client = provider.GetRequiredService<IHttpClientFactory>().CreateClient();
        client.BaseAddress = new Uri(app.Urls.Single());

        // Act
        var pollingPath = pollingRoute.Replace("{integrationId:guid}", IDENTITY, StringComparison.Ordinal);
        await SendAsync(client, pollingPath, "fast-poll");
        await SendAsync(client, pollingPath, "slow-poll");
        await SendAsync(client, pollingPath, "failed-poll", 503);
        await SendAsync(client, PROBE_PATH, "ordinary-api");
        await SendAsync(client, "/api/PlexAccount/826491?username=hidden-plex-user", "account-operation");
        await SendAsync(client, "/media/private-title.mkv?private-query=private-search", "media-operation");
        await SendAsync(client, "/private-unmatched-path", "unmatched", 404);
        using (
            source
                .StartActivity(nameof(TelemetryActivity.ScheduledConnectionCheck), ActivityKind.Consumer)
                .ShouldNotBeNull()
        )
        {
            await SendAsync(client, "/identity", "scheduled-success");
            await SendAsync(client, "/identity", "scheduled-failure", 503);
        }
        using (source.StartActivity(nameof(TelemetryActivity.ConnectionCheck)).ShouldNotBeNull())
            await SendAsync(client, "/identity", "manual-success");

        using (
            var failed = source
                .StartActivity("GET /private-target", ActivityKind.Client, default(ActivityContext))
                .ShouldNotBeNull()
        )
        {
            failed.SetTag("http.request.method", "GET");
            failed.SetTag("http.request.method_original", "private-method");
            failed.SetTag("http.route", "/private-client-route");
            failed.SetTag("http.request.header.authorization", "private-token");
            failed.SetTag("http.response.header.set-cookie", new[] { "private-cookie" });
            failed.SetTag("error.type", "name_resolution_error");
            failed.SetStatus(ActivityStatusCode.Error, "private-status");
            failed.AddException(new HttpRequestException("private-exception"));
        }

        await app.StopAsync(CancellationToken);
        tracer.ForceFlush().ShouldBeTrue();

        // Assert only the chosen side of each loopback request, not its peer span.
        var exported = string.Concat(traces.Select(body => Encoding.UTF8.GetString(body)));
        exported.ShouldNotContain("fast-poll");
        exported.ShouldContain("slow-poll");
        exported.ShouldContain("failed-poll");
        exported.ShouldContain("ordinary-api");
        exported.ShouldContain("account-operation");
        exported.ShouldNotContain("826491");
        exported.ShouldNotContain("hidden-plex-user");
        exported.ShouldNotContain("scheduled-success");
        exported.ShouldContain("scheduled-failure");
        exported.ShouldContain("manual-success");
        exported.ShouldContain("media-operation");
        exported.ShouldContain("GET /media/{title}");
        exported.ShouldContain("http.route");
        exported.ShouldContain("http.request.method");
        exported.ShouldContain("http.response.status_code");
        exported.ShouldContain("network.protocol.version");
        exported.ShouldContain("name_resolution_error");
        exported.ShouldContain(typeof(HttpRequestException).FullName!);
        exported.ShouldNotContain("exception.message");
        exported.ShouldNotContain("exception.stacktrace");
        exported.ShouldNotContain("private-");
        exported.ShouldNotContain("127.0.0.1");
        foreach (
            var key in new[]
            {
                "url.full",
                "url.path",
                "url.query",
                "server.address",
                "server.port",
                "client.address",
                "network.peer.address",
                "network.peer.port",
                "user_agent.original",
                "http.request.method_original",
                "http.request.header.",
                "http.response.header.",
            }
        )
            exported.ShouldNotContain(key);

        async Task SendAsync(HttpClient http, string path, string probe, int status = 200)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            request.Headers.Add("X-Probe", probe);
            request.Headers.Add("User-Agent", "private-agent/1.0");
            using var response = await http.SendAsync(request, CancellationToken);
            ((int)response.StatusCode).ShouldBe(status);
        }

        static Task Respond(HttpContext context)
        {
            var probe = context.Request.Headers["X-Probe"].ToString();
            if (context.Request.Path != "/identity")
            {
                var span = Activity.Current.ShouldNotBeNull();
                span.SetTag("test.server", probe);
                span.SetEndTime(span.StartTimeUtc.AddMilliseconds(probe == "slow-poll" ? 250 : 249));
            }
            context.Response.StatusCode = probe is "failed-poll" or "scheduled-failure" ? 503 : 200;
            return Task.CompletedTask;
        }
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldCorrelateRealSdkTracesAndLogs_WhilePreservingExistingMaskPolicy(bool unmasked)
    {
        // Arrange: the native exporters send to an isolated receiver, never to PostHog.
        var received = new ConcurrentQueue<(string Path, string Authorization, string? ContentType, byte[] Body)>();
        var receiverBuilder = WebApplication.CreateBuilder();
        receiverBuilder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var receiver = receiverBuilder.Build();
        receiver.Run(async context =>
        {
            using var body = new MemoryStream();
            await context.Request.Body.CopyToAsync(body);
            received.Enqueue(
                (
                    context.Request.Path.Value!,
                    context.Request.Headers.Authorization.ToString(),
                    context.Request.ContentType,
                    body.ToArray()
                )
            );
            if (
                context.Request.Path == TelemetryProtocol.TracesPath
                || context.Request.Path == TelemetryProtocol.LogsPath
            )
                context.Response.ContentType = "application/x-protobuf";
            else
            {
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsync("{}");
            }
        });
        await receiver.StartAsync();
        var ingestionHost = receiver.Urls.Single();
        var ingestionAuthority = new Uri(ingestionHost).Authority;
        var build = new Mock<IAppBuildInfo>();
        build.SetupGet(x => x.HasValidTelemetry).Returns(true);
        build.SetupGet(x => x.TelemetryHost).Returns(ingestionHost);
        build.SetupGet(x => x.TelemetryProjectToken).Returns(PROJECT_TOKEN);
        build.SetupGet(x => x.InformationalVersion).Returns("9.9.9-dev");
        build.SetupGet(x => x.BuildDate).Returns(new DateTimeOffset(2026, 11, 30, 11, 11, 52, TimeSpan.Zero));
        build.SetupGet(x => x.RuntimeMode).Returns("docker");
        build.SetupGet(x => x.RuntimeIdentifier).Returns("linux-x64");
        SetAppRuntimeInfo(runtime =>
        {
            runtime.IsUnmasked = unmasked;
            runtime.SEQ_Url = string.Empty;
            runtime.ConfiguredHostPlatform = "UmbrelOS";
        });
        var runtime = Mock.Container.Resolve<IAppRuntimeInfo>();
        var directory = Directory.CreateTempSubdirectory(nameof(TelemetryLogConfigUnitTests));
        var paths = new Mock<IPathProvider>();
        paths.SetupGet(x => x.LogsDirectory).Returns(directory.FullName);
        var buffer = new LogBufferService();
        var logConfig = new SignalRLogConfig(runtime, paths.Object, buffer, build.Object);
        var logger = logConfig.GetLogger();
        try
        {
            var user = new Mock<IUserService>();
            user.Setup(x => x.GetTelemetryId()).ReturnsAsync(IDENTITY);
            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Configuration.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["PostHog:HostUrl"] = "https://runtime-override.invalid",
                    ["PostHog:ProjectToken"] = "runtime-override",
                }
            );
            builder.Services.AddSingleton(build.Object);
            builder.Services.AddSingleton(runtime);
            builder.Services.AddScoped(_ => user.Object);
            builder.Services.AddSingleton(_ => new ActivitySource(TelemetryProtocol.ActivitySourceName));
            builder.Services.AddSingleton<IUserSettings>(new UserSettings());
            builder.Services.AddSingleton<ITelemetry, Telemetry>();
            builder.Services.AddSingleton<Serilog.ILogger>(logger);
            // Observe real SDK logging through the application logger without including unrelated host logs.
            builder.Logging.ClearProviders();
            builder.Logging.SetMinimumLevel(LogLevel.Debug);
            builder.Logging.AddSerilog(logger);
            builder.Logging.AddFilter<Serilog.Extensions.Logging.SerilogLoggerProvider>(
                (category, _) => category is not null && category.StartsWith("PostHog", StringComparison.Ordinal)
            );
            builder.Services.ConfigureTelemetry(build.Object, runtime);
            builder.Services.PostConfigure<PostHogOptions>(options => options.EnableCompression = false);
            await using var postHogContainer = BuildPostHogContainer(builder.Services);
            builder.Services.AddSingleton(postHogContainer.Resolve<IPostHogClient>());
            // Both hosts share a process: exclude the collector's own incoming requests from instrumentation.
            builder.Services.Configure<AspNetCoreTraceInstrumentationOptions>(options =>
                options.Filter = context => context.Request.Host.Value != ingestionAuthority
            );
            await using var app = builder.Build();
            var applicationTelemetry = app.Services.GetRequiredService<ITelemetry>();
            logConfig.AttachTelemetry(applicationTelemetry);
            using var identityCapture = TestCorrelator.CreateContext();
            await using var backgroundLogger = new LoggerConfiguration()
                .Enrich.With(logConfig)
                .WriteTo.TestCorrelator()
                .CreateLogger();
            backgroundLogger.Information("Before initialization");
            logger.Information("Startup before identity");
            app.UseRouting();
            app.UseMiddleware<TelemetryContextMiddleware>();
            ActivityTraceId operationTrace = default;
            ActivitySpanId operationSpan = default;
            IReadOnlyCollection<LogEvent> requestLogs = [];
            app.MapGet(PROBE_PATH, (ITelemetry telemetry, Serilog.ILogger operationLogger) =>
            {
                using var operation = telemetry.StartActivity(TelemetryActivity.LibrarySync);
                operation.ShouldNotBeNull();
                operationTrace = operation.TraceId;
                operationSpan = operation.SpanId;
                using var capture = TestCorrelator.CreateContext();
                ResultExtensions.LogIfFailed(Result.Fail("Request probe"));
                requestLogs = TestCorrelator.GetLogEventsFromContextId(capture.Id).ToArray();
                operationLogger.Verbose("Below the configured log threshold");
                operationLogger.Information("Native telemetry operation {ApiKey}", LOG_SECRET);
                operationLogger.Warning("Plex account {PlexAccountDisplayName}", "private-plex-name");
                operationLogger.Warning(
                    "Request {@Request}",
                    new
                    {
                        ActiveAccountId = 826491,
                        Email = "private-plex-email",
                        Search = "private-search",
                        PlexServerName = "private-server",
                        ServerAlias = "private-alias",
                        PlexLibraryName = "private-library",
                        PlexLibraryId = 472916,
                        Integrations = new[]
                        {
                            new
                            {
                                Name = "private-integration",
                                Url = "https://example.test/private-hook",
                                IntegrationType = "Radarr",
                            },
                        },
                    }
                );
                operationLogger.Warning("Plex account private-inline-name");
                operationLogger.Warning(new IOException("Plex account private-error-name"), "Account lookup failed");
                operationLogger.Warning("Lookup: {Reason}", "Plex account private-reason-name");
                telemetry.HttpRequestFailed(new IOException("private-plex-failure"), "GET", "/api/PlexAccount/826491");
                telemetry.NotificationsCleared(17);
                return Results.Accepted();
            });
            app.MapGet(FAILURE_PATH, _ =>
                Task.FromException(new InvalidOperationException($"Native failure token={EXCEPTION_SECRET}"))
            );
            await app.StartAsync();
            await applicationTelemetry.InitializeAsync();
            backgroundLogger.Information("Background operation");

            try
            {
                // Act: exercise a real incoming request and native Activity propagation across HttpClient/ASP.NET.
                using var initiatingActivity = new Activity(
                    nameof(ShouldCorrelateRealSdkTracesAndLogs_WhilePreservingExistingMaskPolicy)
                )
                    .SetIdFormat(ActivityIdFormat.W3C)
                    .Start();
                initiatingActivity.ActivityTraceFlags = ActivityTraceFlags.Recorded;
                initiatingActivity.TraceStateString = "vendor=private-trace-state";
                using var http = app.Services.GetRequiredService<IHttpClientFactory>().CreateClient();
                using var request = new HttpRequestMessage(HttpMethod.Get, app.Urls.Single() + PROBE_PATH);
                request.Headers.Add(TelemetryProtocol.SessionIdHeader, SESSION);
                request.Headers.Add("X-POSTHOG-DISTINCT-ID", "untrusted-id");
                using var response = await http.SendAsync(request, CancellationToken);
                response.StatusCode.ShouldBe(System.Net.HttpStatusCode.Accepted);
                using var failedRequest = new HttpRequestMessage(HttpMethod.Get, app.Urls.Single() + FAILURE_PATH);
                failedRequest.Headers.Add(TelemetryProtocol.SessionIdHeader, SESSION);
                using var failedResponse = await http.SendAsync(failedRequest, CancellationToken);
                failedResponse.StatusCode.ShouldBe(System.Net.HttpStatusCode.InternalServerError);
                await app.Services.GetRequiredService<IPostHogClient>().FlushAsync();
                app.Services.GetRequiredService<TracerProvider>().ForceFlush().ShouldBeTrue();
                await logger.DisposeAsync();

                // Assert native wire identities, not a mock echo of a dictionary passed to a sink.
                operationTrace.ShouldBe(initiatingActivity.TraceId);
                var entries = TestCorrelator.GetLogEventsFromContextId(identityCapture.Id);
                entries
                    .Single(x => x.MessageTemplate.Text == "Before initialization")
                    .Properties.ShouldNotContainKey(TelemetryProtocol.DistinctIdTag);
                var background = entries.Single(x => x.MessageTemplate.Text == "Background operation");
                background.GetStringProperty(TelemetryProtocol.DistinctIdTag).ShouldBe(IDENTITY);
                background.Properties.ShouldNotContainKey(TelemetryProtocol.SessionIdTag);
                var error = requestLogs.Single(entry => entry.MessageTemplate.Text == "Request probe");
                error.Level.ShouldBe(LogEventLevel.Error);
                error.TraceId.ShouldBe(operationTrace);
                error.SpanId.ShouldBe(operationSpan);
                error.GetStringProperty(TelemetryProtocol.DistinctIdTag).ShouldBe(IDENTITY);
                error.GetStringProperty(TelemetryProtocol.SessionIdTag).ShouldBe(SESSION);
                var batches = received
                    .Where(item => item.Path != TelemetryProtocol.TracesPath && item.Path != TelemetryProtocol.LogsPath)
                    .ToArray();
                var sdkEvents = new List<JsonElement>();
                foreach (var batch in batches)
                {
                    using var document = JsonDocument.Parse(batch.Body);
                    sdkEvents.AddRange(
                        document.RootElement.GetProperty("batch").EnumerateArray().Select(item => item.Clone())
                    );
                }
                var startup = sdkEvents
                    .Single(item => item.GetProperty("event").GetString() == TelemetryProtocol.ProfileEvent)
                    .GetProperty("properties");
                startup.GetProperty(TelemetryProtocol.ApplicationId).GetString().ShouldBe(runtime.AppRunId);
                startup
                    .GetProperty(TelemetryProtocol.PersonProperties)
                    .GetProperty(TelemetryProtocol.ApplicationId)
                    .GetString()
                    .ShouldBe(runtime.AppRunId);
                startup.GetProperty(TelemetryProtocol.ReleaseChannel).GetString().ShouldBe("local");
                var profile = startup.GetProperty(TelemetryProtocol.PersonProperties);
                profile.GetProperty("host_platform").GetString().ShouldBe("umbrelos");
                profile.GetProperty("host_platform_source").GetString().ShouldBe("configured");
                applicationTelemetry.GetBrowserBootstrap().ShouldNotBeNull().ReleaseChannel.ShouldBe("local");
                var properties = sdkEvents
                    .Single(item =>
                        item.GetProperty("event").GetString() == nameof(TelemetryEvent.NotificationsCleared)
                    )
                    .GetProperty("properties");
                properties.GetProperty(TelemetryProtocol.TraceId).GetString().ShouldBe(operationTrace.ToHexString());
                properties.GetProperty(TelemetryProtocol.SpanId).GetString().ShouldBe(operationSpan.ToHexString());
                properties.GetProperty(TelemetryProtocol.SessionId).GetString().ShouldBe(SESSION);
                properties.GetProperty(TelemetryProtocol.DistinctId).GetString().ShouldBe(IDENTITY);
                properties.GetProperty(TelemetryProperty.DeletedCount).GetInt32().ShouldBe(17);
                properties.GetProperty("host_platform").GetString().ShouldBe("umbrelos");
                properties.GetProperty("host_platform_source").GetString().ShouldBe("configured");
                properties
                    .GetProperty(TelemetryProperty.Outcome)
                    .GetString()
                    .ShouldBe(nameof(TelemetryOutcome.Succeeded));
                var errors = sdkEvents
                    .Where(item => item.GetProperty("event").GetString() == TelemetryProtocol.ExceptionEvent)
                    .Select(item => item.GetProperty("properties"))
                    .ToArray();
                var accountError = errors.Single(item =>
                    item.GetProperty(TelemetryProperty.HttpRoute).GetString() == "/api/PlexAccount"
                );
                accountError
                    .GetProperty(TelemetryProtocol.ExceptionType)
                    .GetString()
                    .ShouldBe(typeof(IOException).FullName);
                accountError.GetRawText().ShouldNotContain("private-plex-failure");
                accountError.GetRawText().ShouldNotContain("826491");
                var nativeError = errors.Single(item =>
                    item.GetProperty(TelemetryProperty.HttpRoute).GetString() == FAILURE_PATH
                );
                nativeError.GetProperty(TelemetryProtocol.TraceId).GetString().ShouldBe(operationTrace.ToHexString());
                nativeError.GetProperty(TelemetryProtocol.SessionId).GetString().ShouldBe(SESSION);
                nativeError.GetProperty(TelemetryProperty.HttpRoute).GetString().ShouldBe(FAILURE_PATH);
                nativeError.GetRawText().ShouldContain(typeof(InvalidOperationException).FullName!);
                nativeError.GetRawText().ShouldNotContain(EXCEPTION_SECRET);
                nativeError.GetProperty("host_platform").GetString().ShouldBe("umbrelos");
                nativeError.GetProperty("host_platform_source").GetString().ShouldBe("configured");
                foreach (var traceExport in received.Where(item => item.Path == TelemetryProtocol.TracesPath))
                {
                    var trace = Encoding.UTF8.GetString(traceExport.Body);
                    trace.ShouldNotContain(EXCEPTION_SECRET);
                    trace.ShouldNotContain("private-trace-state");
                    trace.ShouldNotContain("url.full");
                    trace.ShouldNotContain("url.path");
                }

                var spanBytes = Convert.FromHexString(operationSpan.ToHexString());
                var traceBytes = Convert.FromHexString(operationTrace.ToHexString());
                foreach (var endpoint in new[] { TelemetryProtocol.TracesPath, TelemetryProtocol.LogsPath })
                {
                    var correlated = received
                        .Where(item => item.Path == endpoint && item.Body.AsSpan().IndexOf(spanBytes) >= 0)
                        .ToArray();
                    if (endpoint == TelemetryProtocol.TracesPath)
                        correlated.ShouldHaveSingleItem();
                    else
                        correlated.ShouldNotBeEmpty();
                    foreach (var batch in correlated)
                    {
                        batch.Authorization.ShouldBe($"{TelemetryProtocol.BearerScheme} {PROJECT_TOKEN}");
                        batch.ContentType.ShouldBe("application/x-protobuf");
                        batch.Body.AsSpan().IndexOf(traceBytes).ShouldBeGreaterThanOrEqualTo(0);
                    }
                    var attributes = string.Concat(correlated.Select(batch => Encoding.UTF8.GetString(batch.Body)));
                    attributes.ShouldContain(TelemetryProtocol.SessionIdTag);
                    attributes.ShouldContain(SESSION);
                    attributes.ShouldContain(TelemetryProtocol.DistinctIdTag);
                    attributes.ShouldContain(IDENTITY);
                    attributes.ShouldContain(TelemetryProtocol.ServiceName);
                    attributes.ShouldContain(TelemetryProtocol.Service);
                    attributes.ShouldContain("9.9.9-dev");
                    attributes.ShouldContain(TelemetryProtocol.ReleaseChannel);
                    attributes.ShouldContain("local");
                    attributes.ShouldContain(runtime.AppRunId);
                    attributes.ShouldContain("host_platform");
                    attributes.ShouldContain("umbrelos");
                    attributes.ShouldContain("host_platform_source");
                    attributes.ShouldContain("configured");
                    if (endpoint == TelemetryProtocol.LogsPath)
                    {
                        attributes.ShouldContain("telemetry.sdk.name");
                        attributes.ShouldContain("serilog");
                        attributes.ShouldContain("Plex account {PlexAccountDisplayName}");
                        attributes.ShouldContain("Request {@Request}");
                        attributes.Contains("private-plex-name", StringComparison.Ordinal).ShouldBe(unmasked);
                        attributes.Contains("private-plex-email", StringComparison.Ordinal).ShouldBe(unmasked);
                        attributes.Contains("826491", StringComparison.Ordinal).ShouldBe(unmasked);
                        attributes.Contains("private-search", StringComparison.Ordinal).ShouldBe(unmasked);
                        attributes.Contains("private-server", StringComparison.Ordinal).ShouldBe(unmasked);
                        attributes.Contains("private-alias", StringComparison.Ordinal).ShouldBe(unmasked);
                        attributes.Contains("private-library", StringComparison.Ordinal).ShouldBe(unmasked);
                        attributes.Contains("private-integration", StringComparison.Ordinal).ShouldBe(unmasked);
                        attributes.Contains("private-hook", StringComparison.Ordinal).ShouldBe(unmasked);
                        attributes.ShouldContain("472916");
                        attributes.ShouldContain("Radarr");
                        attributes.ShouldNotContain("private-inline-name");
                        attributes.ShouldNotContain("Account lookup failed");
                        attributes.ShouldNotContain("private-reason-name");
                        attributes.ShouldContain("telemetry.sdk.language");
                        attributes.ShouldContain("dotnet");
                        attributes.ShouldContain("telemetry.sdk.version");
                        attributes.ShouldNotContain("build_date");
                        attributes.Contains(LOG_SECRET, StringComparison.Ordinal).ShouldBe(unmasked);
                        attributes.ShouldNotContain("Below the configured log threshold");
                    }
                    else
                    {
                        attributes.ShouldContain("build_date");
                        attributes.ShouldContain("2026-11-30T11:11:52.0000000+00:00");
                    }
                }

                var localLog = await File.ReadAllTextAsync(
                    Directory.GetFiles(directory.FullName, "log*.txt").Single(),
                    CancellationToken
                );
                localLog.Contains(LOG_SECRET, StringComparison.Ordinal).ShouldBe(unmasked);
                localLog.ShouldNotContain("Below the configured log threshold");
                var localEvents = buffer.GetAll();
                localEvents.Length.ShouldBe(7);
                localLog.ShouldContain("private-inline-name");
                localLog.ShouldContain("Account lookup failed");
                localLog.ShouldContain("private-reason-name");
                localLog.Contains("private-plex-name", StringComparison.Ordinal).ShouldBe(unmasked);
                localLog.Contains("private-plex-email", StringComparison.Ordinal).ShouldBe(unmasked);
                localLog.Contains("826491", StringComparison.Ordinal).ShouldBe(unmasked);
                localLog.ShouldContain("private-search");
                localLog.ShouldContain("private-server");
                localLog.ShouldContain("private-alias");
                localLog.ShouldContain("private-library");
                localLog.ShouldContain("private-integration");
                localLog.ShouldContain("private-hook");
                localEvents[0].Message.ShouldBe("Startup before identity");
                localEvents[1].Message.Contains(LOG_SECRET, StringComparison.Ordinal).ShouldBe(unmasked);
            }
            finally
            {
                await app.StopAsync();
                await receiver.StopAsync();
            }
        }
        finally
        {
            await logger.DisposeAsync();
        }
    }

    [Test]
    [Arguments(false, false, false)]
    [Arguments(true, true, false)]
    [Arguments(true, false, true)]
    [Arguments(true, true, true)]
    public async Task ShouldPreventTransmissionWhileRequestsAndLocalLogsContinue_WhenTelemetryIsUnavailable(
        bool configured,
        bool optedOut,
        bool forcedOff
    )
    {
        var received = new ConcurrentQueue<string>();
        var receiverBuilder = WebApplication.CreateBuilder();
        receiverBuilder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var receiver = receiverBuilder.Build();
        receiver.Run(context =>
        {
            received.Enqueue(context.Request.Path.Value!);
            return Task.CompletedTask;
        });
        await receiver.StartAsync();
        var build = new MockAppBuildInfo
        {
            TelemetryHost = configured ? receiver.Urls.Single() : string.Empty,
            TelemetryProjectToken = configured ? PROJECT_TOKEN : string.Empty,
        };
        SetAppRuntimeInfo(runtime =>
        {
            runtime.SEQ_Url = string.Empty;
            runtime.IsTelemetryDisabled = forcedOff;
            runtime.IsUnmasked = optedOut && forcedOff;
        });
        var runtime = Mock.Container.Resolve<IAppRuntimeInfo>();
        var directory = Directory.CreateTempSubdirectory(nameof(TelemetryLogConfigUnitTests));
        var paths = new Mock<IPathProvider>();
        paths.SetupGet(x => x.LogsDirectory).Returns(directory.FullName);
        var buffer = new LogBufferService();
        var settings = new UserSettings { GeneralSettings = { ShareUsageAndErrorReports = !optedOut } };
        var logConfig = new SignalRLogConfig(runtime, paths.Object, buffer, build);
        var logger = logConfig.GetLogger(LogEventLevel.Information);
        try
        {
            var user = new Mock<IUserService>(MockBehavior.Strict);
            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Configuration.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["PostHog:HostUrl"] = receiver.Urls.Single(),
                    ["PostHog:ProjectToken"] = PROJECT_TOKEN,
                    ["PostHog:Disabled"] = bool.FalseString,
                }
            );
            builder.Services.AddSingleton<IAppBuildInfo>(build);
            builder.Services.AddSingleton(runtime);
            builder.Services.AddScoped(_ => user.Object);
            builder.Services.AddSingleton(_ => new ActivitySource(TelemetryProtocol.ActivitySourceName));
            builder.Services.AddSingleton<IUserSettings>(settings);
            builder.Services.AddSingleton<ITelemetry, Telemetry>();
            builder.Services.AddSingleton<Serilog.ILogger>(logger);
            builder.Services.ConfigureTelemetry(build, runtime);
            await using var postHogContainer = BuildPostHogContainer(builder.Services);
            builder.Services.AddSingleton(postHogContainer.Resolve<IPostHogClient>());
            await using var app = builder.Build();
            logConfig.AttachTelemetry(app.Services.GetRequiredService<ITelemetry>());
            app.UseRouting();
            app.UseMiddleware<TelemetryContextMiddleware>();
            app.MapGet(PROBE_PATH, (ITelemetry telemetry, Serilog.ILogger operationLogger) =>
            {
                using var operation = telemetry.StartActivity(TelemetryActivity.LibrarySync);
                operation.ShouldBeNull();
                telemetry.IsEnabled.ShouldBeFalse();
                telemetry.IsDisabledByEnvironment.ShouldBe(forcedOff);
                telemetry.DistinctId.ShouldBeNull();
                telemetry.GetBrowserBootstrap().ShouldBeNull();
                telemetry.InstallationCompleted();
                telemetry.NotificationsCleared(17);
                telemetry.CaptureException(
                    new IOException("Unavailable optional service"),
                    TelemetryActivity.LibrarySync
                );
                operationLogger.Information("Business operation completed without telemetry configuration");
                return Results.NoContent();
            });
            await app.StartAsync();
            await app.Services.GetRequiredService<ITelemetry>().InitializeAsync();
            try
            {
                using var http = app.Services.GetRequiredService<IHttpClientFactory>().CreateClient();
                using var response = await http.GetAsync(app.Urls.Single() + PROBE_PATH, CancellationToken);
                response.StatusCode.ShouldBe(System.Net.HttpStatusCode.NoContent);
                await app.Services.GetRequiredService<IPostHogClient>().FlushAsync();
                var tracer = app.Services.GetService<TracerProvider>();
                if (!configured || forcedOff)
                    tracer.ShouldBeNull();
                else
                    tracer.ShouldNotBeNull().ForceFlush().ShouldBeTrue();
                await logger.DisposeAsync();
                received.ShouldBeEmpty();
                user.Verify(x => x.GetTelemetryId(), Times.Never());
                buffer.GetAll().Single().Message.ShouldContain("Business operation completed");
                (
                    await File.ReadAllTextAsync(
                        Directory.GetFiles(directory.FullName, "log*.txt").Single(),
                        CancellationToken
                    )
                ).ShouldContain("Business operation completed");
            }
            finally
            {
                await app.StopAsync();
                await receiver.StopAsync();
            }
        }
        finally
        {
            await logger.DisposeAsync();
        }
    }

    [Test]
    public async Task ShouldExportOnlyLogsWrittenWhileTelemetryIsEnabled()
    {
        // Arrange
        var logs = new ConcurrentQueue<string>();
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var receiver = builder.Build();
        receiver.MapPost(TelemetryProtocol.LogsPath, async context =>
        {
            using var body = new MemoryStream();
            await context.Request.Body.CopyToAsync(body, context.RequestAborted);
            logs.Enqueue(Encoding.UTF8.GetString(body.GetBuffer(), 0, (int)body.Length));
            context.Response.ContentType = "application/x-protobuf";
        });
        await receiver.StartAsync(CancellationToken);
        var build = new MockAppBuildInfo
        {
            TelemetryHost = receiver.Urls.Single(),
            TelemetryProjectToken = PROJECT_TOKEN,
        };
        var runtime = new MockAppRuntimeInfo { SEQ_Url = string.Empty };
        var paths = new Mock<IPathProvider>();
        paths.SetupGet(x => x.LogsDirectory).Returns(Directory.CreateTempSubdirectory().FullName);
        var buffer = new LogBufferService();
        var config = new SignalRLogConfig(runtime, paths.Object, buffer, build);
        var user = new Mock<IUserService>();
        user.Setup(x => x.GetTelemetryId()).ReturnsAsync(IDENTITY);
        using var source = new ActivitySource(TelemetryProtocol.ActivitySourceName);
        using var telemetry = new Telemetry(
            new Mock<IPostHogClient>().Object,
            build,
            runtime,
            user.Object,
            source,
            new UserSettings()
        );

        // Act
        await using (var logger = config.GetLogger())
        {
            logger.Information("Before attachment");
            config.AttachTelemetry(telemetry);
            logger.Information("Before identity");
            await telemetry.InitializeAsync();
            logger.Information("Reporting enabled");
            await telemetry.SetTelemetryEnabledAsync(false);
            logger.Information("After opt-out");
        }
        await receiver.StopAsync(CancellationToken);

        // Assert
        var exported = string.Concat(logs);
        exported.ShouldContain("Reporting enabled");
        exported.ShouldNotContain("Before attachment");
        exported.ShouldNotContain("Before identity");
        exported.ShouldNotContain("After opt-out");
        buffer
            .GetAll()
            .Select(x => x.Message)
            .ShouldBe(["Before attachment", "Before identity", "Reporting enabled", "After opt-out"]);
    }

    [Test]
    public async Task ShouldToggleTelemetryLiveAndReportTransitions_WhenStartedOptedOut()
    {
        var events = Channel.CreateUnbounded<JsonElement>();
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var receiver = builder.Build();
        receiver.MapPost("/batch", async context =>
        {
            using var payload = await JsonDocument.ParseAsync(
                context.Request.Body,
                cancellationToken: context.RequestAborted
            );
            foreach (var item in payload.RootElement.GetProperty("batch").EnumerateArray())
            {
                events.Writer.TryWrite(item.Clone());
            }
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsync("{}");
        });
        await receiver.StartAsync(CancellationToken);
        var build = new MockAppBuildInfo
        {
            TelemetryHost = receiver.Urls.Single(),
            TelemetryProjectToken = PROJECT_TOKEN,
        };
        var runtime = new MockAppRuntimeInfo();
        var settings = new UserSettings { GeneralSettings = { ShareUsageAndErrorReports = false } };
        var services = new ServiceCollection();
        services.AddLogging();
        services.ConfigureTelemetry(build, runtime);
        services.PostConfigure<PostHogOptions>(options => options.EnableCompression = false);
        await using var container = BuildPostHogContainer(services);
        var user = new Mock<IUserService>(MockBehavior.Strict);
        user.Setup(x => x.GetTelemetryId()).ReturnsAsync(IDENTITY);
        using var source = new ActivitySource(TelemetryProtocol.ActivitySourceName);
        var telemetry = new Telemetry(
            container.Resolve<IPostHogClient>(),
            build,
            runtime,
            user.Object,
            source,
            settings
        );
        try
        {
            await telemetry.InitializeAsync();
            user.Verify(x => x.GetTelemetryId(), Times.Never());
            telemetry.IsEnabled.ShouldBeFalse();

            foreach (var enabled in new[] { true, false })
            {
                await telemetry.SetTelemetryEnabledAsync(enabled);
                telemetry.IsEnabled.ShouldBe(enabled);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(10));
                var item = await events.Reader.ReadAsync(timeout.Token);
                item.GetProperty("event")
                    .GetString()
                    .ShouldBe(
                        enabled ? nameof(TelemetryEvent.TelemetryEnabled) : nameof(TelemetryEvent.TelemetryDisabled)
                    );
                var properties = item.GetProperty("properties");
                properties.GetProperty(TelemetryProtocol.DistinctId).GetString().ShouldBe(IDENTITY);
                properties
                    .GetProperty(TelemetryProtocol.PersonProperties)
                    .GetProperty(TelemetryProfileProperty.TelemetryEnabled)
                    .GetBoolean()
                    .ShouldBe(enabled);
                if (enabled)
                {
                    telemetry.DistinctId.ShouldBe(IDENTITY);
                    telemetry.GetBrowserBootstrap().ShouldNotBeNull().DistinctId.ShouldBe(IDENTITY);
                }
                else
                {
                    telemetry.DistinctId.ShouldBeNull();
                    telemetry.GetBrowserBootstrap().ShouldBeNull();
                    telemetry.BeginRequest(SESSION).ShouldBeNull();
                    telemetry.NotificationsCleared(1);
                    telemetry.CaptureException(new IOException("ordinary failure"), TelemetryActivity.Download);
                }
            }

            user.Verify(x => x.GetTelemetryId(), Times.Once());
            telemetry.Dispose();
            await container.Resolve<IPostHogClient>().FlushAsync();
            events.Reader.TryRead(out _).ShouldBeFalse();
        }
        finally
        {
            telemetry.Dispose();
            await receiver.StopAsync(CancellationToken);
        }
    }

    private static IContainer BuildPostHogContainer(IServiceCollection services)
    {
        var containerBuilder = new ContainerBuilder();
        containerBuilder.Populate(services);
        containerBuilder.RegisterModule<AppHostModule>();
        return containerBuilder.Build();
    }
}
