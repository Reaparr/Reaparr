using System.Diagnostics;
using OpenTelemetry;
using OpenTelemetry.Exporter;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using PostHog;
using PostHog.Config;
using Reaparr.Application.Contracts;

namespace Reaparr.AppHost;

public static partial class Startup
{
    internal static void ConfigureTelemetry(
        this IServiceCollection services,
        IAppBuildInfo appBuildInfo,
        IAppRuntimeInfo appRuntimeInfo
    )
    {
        var canTransmit = appBuildInfo.HasValidTelemetry && !appRuntimeInfo.IsTelemetryDisabled;
        services
            .AddOptions<PostHogOptions>()
            .Configure(options =>
            {
                options.Disabled = !canTransmit;
                if (!canTransmit)
                    return;

                options.HostUrl = new Uri(appBuildInfo.TelemetryHost, UriKind.Absolute);
                options.ProjectToken = appBuildInfo.TelemetryProjectToken;
                options.BeforeSend = Telemetry.SanitizeExceptionEvent;
            });
        services.AddPostHog();

        if (!canTransmit)
            return;

        var ingestionHost = new Uri(appBuildInfo.TelemetryHost, UriKind.Absolute);
        var assetOrigin = TelemetryProxy.GetAssetOrigin(ingestionHost);
        var host = appBuildInfo.GetHostPlatform(appRuntimeInfo);
        services
            .AddOpenTelemetry()
            .ConfigureResource(resource =>
                resource
                    .AddService(TelemetryProtocol.Service, serviceVersion: appBuildInfo.InformationalVersion)
                    .AddAttributes(
                        new Dictionary<string, object>
                        {
                            [TelemetryProperty.BuildDate] = appBuildInfo.BuildDate.ToString(
                                "O",
                                System.Globalization.CultureInfo.InvariantCulture
                            ),
                            [TelemetryProtocol.ReleaseChannel] = appBuildInfo.GetReleaseChannel(),
                            [TelemetryProtocol.OperatingSystem] = appBuildInfo.CurrentOS.ToString(),
                            [TelemetryProtocol.RuntimePlatform] = appBuildInfo.RuntimeMode,
                            [TelemetryProperty.HostPlatform] = host.Platform,
                            [TelemetryProperty.HostPlatformSource] = host.Source,
                            [TelemetryProtocol.RuntimeEnvironment] = appRuntimeInfo.DotnetEnvironment,
                            [TelemetryProtocol.RuntimeIdentifier] = appBuildInfo.RuntimeIdentifier,
                            [TelemetryProtocol.ApplicationId] = appRuntimeInfo.AppRunId,
                        }
                    )
            )
            .WithTracing(tracing =>
                tracing
                    .SetSampler(new ParentBasedSampler(new AlwaysOnSampler()))
                    .AddSource(TelemetryProtocol.ActivitySourceName)
                    .AddAspNetCoreInstrumentation(options =>
                    {
                        options.RecordException = false;
                        options.Filter = context =>
                            !context.Request.Path.StartsWithSegments(TelemetryProtocol.ProxyPath);
                    })
                    .AddHttpClientInstrumentation(options =>
                    {
                        options.RecordException = false;
                        options.FilterHttpRequestMessage = request =>
                            request.RequestUri is not { } target
                            || !TelemetryProxy.IsTelemetryDestination(target, ingestionHost, assetOrigin);
                    })
                    .AddProcessor(sp => new RoutineRequestProcessor(sp.GetService<ITelemetry>()))
                    .AddOtlpExporter(options =>
                    {
                        options.Endpoint = new Uri(
                            $"{appBuildInfo.TelemetryHost.TrimEnd('/')}{TelemetryProtocol.TracesPath}"
                        );
                        options.Protocol = OtlpExportProtocol.HttpProtobuf;
                        options.Headers =
                            $"{TelemetryProtocol.AuthorizationHeader}={TelemetryProtocol.BearerScheme} {appBuildInfo.TelemetryProjectToken}";
                    })
            );
    }

    internal sealed class RoutineRequestProcessor : BaseProcessor<Activity>
    {
        private readonly ITelemetry? _telemetry;

        public RoutineRequestProcessor(ITelemetry? telemetry = null)
        {
            _telemetry = telemetry;
        }

        public override void OnEnd(Activity data)
        {
            if (_telemetry?.ShouldExportTrace(data) == false)
            {
                data.ActivityTraceFlags &= ~ActivityTraceFlags.Recorded;
                return;
            }

            // Child operations inherit the raw tracestate header. Keep trace/parent IDs, not vendor data.
            data.TraceStateString = string.Empty;
            if (data.Kind is not (ActivityKind.Client or ActivityKind.Server))
                return;

            var method = data.GetTagItem("http.request.method") as string;
            var route = data.Kind == ActivityKind.Server ? data.GetTagItem("http.route") as string : null;
            // Classify before removing the URL used to recognize identity probes and static assets.
            if (IsRoutineRequest(data, method, route))
            {
                data.ActivityTraceFlags &= ~ActivityTraceFlags.Recorded;
                return;
            }

            var name = method is null or "_OTHER" ? "HTTP" : method;
            data.DisplayName = route is null ? name : $"{name} {route}";
            if (data.StatusDescription is not null)
                data.SetStatus(data.Status);

            foreach (var (key, _) in data.EnumerateTagObjects())
            {
                if (
                    key
                        is "url.full"
                            or "url.path"
                            or "url.query"
                            or "http.request.method_original"
                            or "user_agent.original"
                            or "server.address"
                            or "server.port"
                            or "client.address"
                            or "client.port"
                            or "network.peer.address"
                            or "network.peer.port"
                            or "network.local.address"
                            or "network.local.port"
                    || (key == "http.route" && route is null)
                    || key.StartsWith("http.request.header.", StringComparison.Ordinal)
                    || key.StartsWith("http.response.header.", StringComparison.Ordinal)
                )
                    data.SetTag(key, null);
            }

            // HttpClient can call Activity.AddException independently of OTel's RecordException setting.
            foreach (ref var entry in data.EnumerateEvents())
            {
                if (entry.Name != "exception")
                    continue;

                ActivityTagsCollection? tags = null;
                foreach (var (key, value) in entry.EnumerateTagObjects())
                {
                    if (key == "exception.type" && value is string type)
                    {
                        tags = new() { [key] = type };
                        break;
                    }
                }
                entry = new ActivityEvent(entry.Name, entry.Timestamp, tags);
            }
        }

        private static bool IsRoutineRequest(Activity data, string? method, string? route)
        {
            if (
                data.Status == ActivityStatusCode.Error
                || data.Duration >= TimeSpan.FromMilliseconds(250)
                || method is not ("GET" or "HEAD")
                || data.GetTagItem("http.response.status_code") is not (200 or 204 or 304)
            )
                return false;

            if (data.Kind == ActivityKind.Client)
                return data.Parent?.OperationName == nameof(TelemetryActivity.ScheduledConnectionCheck)
                    && data.GetTagItem("url.full") is string url
                    && Uri.TryCreate(url, UriKind.Absolute, out var uri)
                    && uri.AbsolutePath == "/identity";

            return route
                    is PublicApiRoutes.DownloadClient + "/app/webapiVersion"
                        or PublicApiRoutes.DownloadClient + "/app/preferences"
                        or PublicApiRoutes.DownloadClient + "/torrents/info"
                        or PublicApiRoutes.DownloadClient + "/torrents/categories"
                        or "/health"
                        or "/healthz"
                || (route is null && data.GetTagItem("url.path") is string path && IsStaticAsset(path));
        }

        private static bool IsStaticAsset(string path) =>
            path.StartsWith("/_nuxt/", StringComparison.Ordinal)
            || path.StartsWith("/img/", StringComparison.Ordinal)
            || path
                is "/favicon.ico"
                    or "/favicon.svg"
                    or "/apple-touch-icon.png"
                    or "/apple-touch-icon-precomposed.png"
                    or "/background-effect.js";
    }
}
