using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Reaparr.Environment;
using Serilog.Events;

namespace Reaparr.Logging.UnitTests;

public class LogConfigUnitTests : BaseUnitTest
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldRespectMaskingMode_WhenWritingAccountDisplayName(bool unmasked)
    {
        var directory = Directory.CreateTempSubdirectory(nameof(LogConfigUnitTests));
        var paths = new Mock<IPathProvider>();
        paths.SetupGet(x => x.LogsDirectory).Returns(directory.FullName);
        var runtime = new MockAppRuntimeInfo { SEQ_Url = string.Empty, IsUnmasked = unmasked };
        var build = new MockAppBuildInfo { TelemetryHost = string.Empty, TelemetryProjectToken = string.Empty };
        const string name = "PlainAccountAlias";
        await using (var logger = new ProductionLogConfig(runtime, paths.Object, build).GetLogger())
        {
            logger.Debug("Validated {PlexAccountDisplayName}", name);
            logger.Warning("Verification required for {PlexAccountDisplayName}", name);
        }

        var file = Directory.GetFiles(directory.FullName, "log*.txt").ShouldHaveSingleItem();
        var lines = await File.ReadAllLinesAsync(file, CancellationToken);
        lines.Single(line => line.Contains("Validated ")).Contains(name).ShouldBe(unmasked);
        lines.Single(line => line.Contains("Verification required for ")).Contains(name).ShouldBe(unmasked);
    }

    [Test]
    public async Task ShouldPersistOnlyAcceptedEvents_WhenTelemetryAndSeqAreAbsent()
    {
        // Arrange
        var directory = Directory.CreateTempSubdirectory(nameof(LogConfigUnitTests));
        var pathProvider = new Mock<IPathProvider>();
        pathProvider.SetupGet(x => x.LogsDirectory).Returns(directory.FullName);
        var runtimeInfo = new MockAppRuntimeInfo { SEQ_Url = string.Empty, SEQ_ApiKey = string.Empty };
        var buildInfo = new MockAppBuildInfo { TelemetryHost = string.Empty, TelemetryProjectToken = string.Empty };
        const string marker = "I108-file-without-telemetry";

        // Act
        await using (
            var logger = new ProductionLogConfig(runtimeInfo, pathProvider.Object, buildInfo).GetLogger(
                LogEventLevel.Warning
            )
        )
        {
            logger.Information("Filtered-out I108 event");
            logger.Warning("Persisted {Marker}", marker);
        }

        // Assert
        var file = Directory.GetFiles(directory.FullName, "log*.txt").ShouldHaveSingleItem();
        var content = await File.ReadAllTextAsync(file, CancellationToken);
        content.ShouldContain(marker);
        content.ShouldNotContain("Filtered-out I108 event");
        content.ShouldNotContain("\u001b");
    }

    [Test]
    public async Task ShouldDeliverToSeqAndFile_WhenTelemetryCredentialsAreAbsent()
    {
        // Arrange
        var directory = Directory.CreateTempSubdirectory(nameof(LogConfigUnitTests));
        var pathProvider = new Mock<IPathProvider>();
        pathProvider.SetupGet(x => x.LogsDirectory).Returns(directory.FullName);
        var received = new ConcurrentQueue<(string ApiKey, string Body)>();
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var receiver = builder.Build();
        receiver.MapPost("/{**path}", async (HttpRequest request) =>
        {
            using var reader = new StreamReader(request.Body);
            var body = await reader.ReadToEndAsync(request.HttpContext.RequestAborted);
            received.Enqueue((request.Headers["X-Seq-ApiKey"].ToString(), body));
            return Results.Content(
                "{\"MinimumLevelAccepted\":null}",
                "application/json",
                statusCode: StatusCodes.Status201Created
            );
        });
        await receiver.StartAsync(CancellationToken);
        var runtimeInfo = new MockAppRuntimeInfo
        {
            SEQ_Url = receiver.Urls.Single(),
            SEQ_ApiKey = "local-seq-test-key",
        };
        var buildInfo = new MockAppBuildInfo { TelemetryHost = string.Empty, TelemetryProjectToken = string.Empty };
        const string marker = "I108-seq-and-file-without-telemetry";

        // Act
        await using (
            var logger = new ProductionLogConfig(runtimeInfo, pathProvider.Object, buildInfo).GetLogger(
                LogEventLevel.Warning
            )
        )
        {
            logger.Information("Filtered-out I108 event");
            logger.Here().Warning("Persisted {Marker}", marker);
        }
        await receiver.StopAsync(CancellationToken);

        // Assert
        var delivery = received.ShouldHaveSingleItem();
        delivery.ApiKey.ShouldBe(runtimeInfo.SEQ_ApiKey);
        var eventJson = delivery.Body.Split('\n', StringSplitOptions.RemoveEmptyEntries).ShouldHaveSingleItem();
        using var logEvent = JsonDocument.Parse(eventJson);
        logEvent.RootElement.GetProperty("@mt").GetString().ShouldBe("Persisted {Marker}");
        logEvent.RootElement.GetProperty("@l").GetString().ShouldBe("Warning");
        logEvent.RootElement.GetProperty("Marker").GetString().ShouldBe(marker);
        logEvent.RootElement.GetProperty("AppRunId").GetString().ShouldBe(runtimeInfo.AppRunId);
        var line = logEvent.RootElement.GetProperty("LogLineNumber").GetInt32();
        line.ShouldBeGreaterThan(0);
        logEvent.RootElement.GetProperty("LogFileName").GetString().ShouldBe("LogConfig.UnitTests.cs");
        logEvent
            .RootElement.GetProperty("LogMethodName")
            .GetString()
            .ShouldBe(nameof(ShouldDeliverToSeqAndFile_WhenTelemetryCredentialsAreAbsent));
        var file = Directory.GetFiles(directory.FullName, "log*.txt").ShouldHaveSingleItem();
        var content = await File.ReadAllTextAsync(file, CancellationToken);
        content.ShouldContain(marker);
        content.ShouldContain(
            $"[LogConfig.UnitTests.cs:{line}.{nameof(ShouldDeliverToSeqAndFile_WhenTelemetryCredentialsAreAbsent)}()]"
        );
        content.ShouldNotContain("Filtered-out I108 event");
        content.ShouldNotContain("\u001b");
    }

    [Test]
    [Arguments(null, false)]
    [Arguments("", false)]
    [Arguments("active-session", false)]
    [Arguments("active-session", true)]
    public async Task ShouldApplyPostHogPrivacyWithoutChangingSeqOrFileLogs(string? sessionId, bool unmasked)
    {
        // Arrange
        var directory = Directory.CreateTempSubdirectory(nameof(LogConfigUnitTests));
        var pathProvider = new Mock<IPathProvider>();
        pathProvider.SetupGet(x => x.LogsDirectory).Returns(directory.FullName);
        var logs = new ConcurrentQueue<string>();
        var seq = new ConcurrentQueue<string>();
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var receiver = builder.Build();
        receiver.MapPost("/{**path}", async (HttpRequest request) =>
        {
            using var body = new MemoryStream();
            await request.Body.CopyToAsync(body, request.HttpContext.RequestAborted);
            var payload = Encoding.UTF8.GetString(body.GetBuffer(), 0, (int)body.Length);
            if (request.Path == TelemetryProtocol.LogsPath)
            {
                logs.Enqueue(payload);
                return Results.Bytes(Array.Empty<byte>(), "application/x-protobuf");
            }

            seq.Enqueue(payload);
            return Results.Content("{\"MinimumLevelAccepted\":null}", "application/json", statusCode: 201);
        });
        await receiver.StartAsync(CancellationToken);
        var host = receiver.Urls.Single();
        var runtime = new MockAppRuntimeInfo { SEQ_Url = host, IsUnmasked = unmasked };
        var build = new MockAppBuildInfo { TelemetryHost = host, TelemetryProjectToken = "phc_loopback_test" };
        var taskId = Guid.Parse("7e46fd77-e1a0-4f23-99e9-36309cf9638b");

        var context = new DefaultHttpContext();
        context.Request.Method = HttpMethods.Get;
        context.Request.Scheme = "https";
        context.Request.Host = new HostString("example.test");
        context.Request.Path = "/api/probe";
        if (sessionId is not null && sessionId.Length > 0)
            context.Request.QueryString = new QueryString("?category=movies");
        // Act
        await using (var logger = new ProductionLogConfig(runtime, pathProvider.Object, build).GetLogger())
        {
            logger
                .ForContext("ConnectionId", "connection-test")
                .ForContext("RequestId", "request-test")
                .ForContext("telemetry_name", "friendly-label")
                .ForContext("quartz.scheduler.id", "scheduler-id")
                .ForContext("quartz.scheduler.name", "Reaparr Scheduler")
                .ForContext("fire_instance_id", "job-fire-id")
                .ForContext(TelemetryProtocol.DistinctIdTag, "person-test")
                .ForContext(TelemetryProtocol.SessionIdTag, sessionId)
                .Here()
                .DebugApiCall(context);
            logger.ForContext("DownloadProgress", true).Debug("Local transfer update {Percentage}", 42);
            logger.ForContext("EventName", "DownloadFinished")
                .Information(
                    "Download summary {DownloadTaskId} ({MediaFileName}) ended with {Outcome}: {FileSizeBytes} bytes in {DurationMilliseconds} ms at {AverageSpeedBytesPerSecond} bytes/s",
                    taskId,
                    "private-video.mkv",
                    "Succeeded",
                    4294967296L,
                    8192,
                    524288000
                );
            logger.Debug(
                "Moving {DownloadTaskFullTitle} from {SourcePath} to {DestinationPath}",
                "private-title",
                "/private-source/video",
                "/private-target/video"
            );
            logger.Warning("Skipped library {LibraryName}", "Plex account private-inline-library");
        }
        await receiver.StopAsync(CancellationToken);

        // Assert
        var exported = string.Concat(logs);
        exported.ShouldNotContain("Local transfer update");
        exported.ShouldContain("Download summary");
        exported.ShouldContain("DownloadFinished");
        exported.ShouldContain(taskId.ToString());
        exported.ShouldContain("Succeeded");
        exported.ShouldContain("4294967296 bytes in 8192 ms at 524288000 bytes/s");
        exported.ShouldContain("Moving {DownloadTaskFullTitle} from {SourcePath} to {DestinationPath}");
        exported.ShouldNotContain("Skipped library");
        exported.ShouldContain("{Method}: {RequestPath}");
        exported.Contains("/api/probe", StringComparison.Ordinal).ShouldBe(unmasked);
        exported.Contains("movies", StringComparison.Ordinal).ShouldBe(unmasked && context.Request.Query.Count > 0);
        if (!unmasked)
            exported.ShouldContain("***MASKED***");
        exported.ShouldContain("job-fire-id");
        exported.ShouldContain("person-test");
        exported.ShouldContain("telemetry_name");
        exported.ShouldNotContain("quartz.scheduler.");
        exported.ShouldNotContain("scheduler-id");
        exported.ShouldNotContain("Reaparr Scheduler");
        exported.ShouldNotContain("EndpointPath");
        exported.Contains("Query", StringComparison.Ordinal).ShouldBe(context.Request.Query.Count > 0);
        exported.ShouldContain(TelemetryProtocol.ApplicationId);
        exported.ShouldContain(runtime.AppRunId);
        exported.ShouldContain("request-test");
        exported.ShouldContain("LogConfig.UnitTests.cs");
        exported.ShouldNotContain("AppRunId");
        exported.ShouldNotContain("ConnectionId");
        exported.ShouldNotContain("FilePath");
        if (string.IsNullOrEmpty(sessionId))
            exported.ShouldNotContain(TelemetryProtocol.SessionIdTag);
        else
            exported.ShouldContain(sessionId);

        var lines = string.Join('\n', seq).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        lines.Count(line => line.Contains("Local transfer update", StringComparison.Ordinal)).ShouldBe(1);
        var file = Directory.GetFiles(directory.FullName, "log*.txt").ShouldHaveSingleItem();
        var fileContent = await File.ReadAllTextAsync(file, CancellationToken);
        fileContent.ShouldContain("Local transfer update 42");
        fileContent.ShouldContain("Plex account private-inline-library");
        foreach (var value in new[] { "private-video.mkv", "private-title", "/private-source/video", "/private-target/video" })
        {
            exported.Contains(value, StringComparison.Ordinal).ShouldBe(unmasked);
            fileContent.ShouldContain(value);
            lines.ShouldContain(line => line.Contains(value, StringComparison.Ordinal));
        }
        using var local = JsonDocument.Parse(
            lines.Single(line => line.Contains("request-test", StringComparison.Ordinal))
        );
        local.RootElement.GetProperty("AppRunId").GetString().ShouldBe(runtime.AppRunId);
        local.RootElement.GetProperty("ConnectionId").GetString().ShouldBe("connection-test");
        local.RootElement.GetProperty("EndpointPath").GetString().ShouldEndWith("/api/probe");
        local.RootElement.GetProperty("telemetry_name").GetString().ShouldBe("friendly-label");
        var scheduler = local.RootElement.GetProperty("quartz").GetProperty("scheduler");
        scheduler.GetProperty("id").GetString().ShouldBe("scheduler-id");
        scheduler.GetProperty("name").GetString().ShouldBe("Reaparr Scheduler");
        local.RootElement.GetProperty("LogFilePath").GetString().ShouldEndWith("LogConfig.UnitTests.cs");
        local.RootElement.GetProperty(TelemetryProtocol.SessionIdTag).GetString().ShouldBe(sessionId);
    }

    private sealed class ProductionLogConfig : LogConfig
    {
        protected override bool IsTelemetryLogExportEnabled => true;

        public ProductionLogConfig(IAppRuntimeInfo runtimeInfo, IPathProvider pathProvider, IAppBuildInfo buildInfo)
            : base(runtimeInfo, pathProvider, buildInfo) { }
    }
}
