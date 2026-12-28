using System.Diagnostics;
using OpenTelemetry;
using OpenTelemetry.Exporter;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using PostHog;
using PostHog.Config;

namespace Reaparr.AppHost;

public static partial class Startup
{
    internal static void ConfigureTelemetry(
        this IServiceCollection services,
        IAppBuildInfo appBuildInfo,
        IAppRuntimeInfo appRuntimeInfo
    )
    {
        services
            .AddOptions<PostHogOptions>()
            .Configure(options =>
            {
                options.Disabled = !appBuildInfo.HasValidTelemetry;
                if (!appBuildInfo.HasValidTelemetry)
                    return;

                options.HostUrl = new Uri(appBuildInfo.TelemetryHost, UriKind.Absolute);
                options.ProjectToken = appBuildInfo.TelemetryProjectToken;
                options.BeforeSend = Telemetry.SanitizeExceptionEvent;
            });
        services.AddPostHog();

        if (!appBuildInfo.HasValidTelemetry)
            return;

        var ingestionHost = new Uri(appBuildInfo.TelemetryHost, UriKind.Absolute);
        var assetOrigin = TelemetryProxy.GetAssetOrigin(ingestionHost);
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
                    .AddProcessor(new RoutineRequestProcessor())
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
        public override void OnEnd(Activity data)
        {
            if (
                data.GetTagItem("url.path") is string requestPath
                && PlexAccountPrivacy.ContainsAccountData(requestPath)
            )
            {
                data.SetTag("url.path", null);
                data.SetTag("url.query", null);
            }
            if (data.GetTagItem("url.full") is string target && PlexAccountPrivacy.ContainsAccountData(target))
                data.SetTag("url.full", null);
            if (data.StatusDescription is { } description && PlexAccountPrivacy.ContainsAccountData(description))
                data.SetStatus(data.Status);

            if (
                data.Kind is not (ActivityKind.Client or ActivityKind.Server)
                || data.Status == ActivityStatusCode.Error
                || data.Duration >= TimeSpan.FromMilliseconds(250)
                || data.GetTagItem("http.request.method") is not ("GET" or "HEAD")
                || data.GetTagItem("http.response.status_code") is not (200 or 204 or 304)
            )
                return;

            if (data.Kind == ActivityKind.Client)
            {
                if (
                    data.Parent?.OperationName == nameof(TelemetryActivity.ScheduledConnectionCheck)
                    && data.GetTagItem("url.full") is string url
                    && Uri.TryCreate(url, UriKind.Absolute, out var uri)
                    && uri.AbsolutePath == "/identity"
                )
                    data.ActivityTraceFlags &= ~ActivityTraceFlags.Recorded;
                return;
            }

            var route = data.GetTagItem("http.route") as string;
            if (
                route
                    is PublicApiRoutes.DownloadClient + "/app/webapiVersion"
                        or PublicApiRoutes.DownloadClient + "/app/preferences"
                        or PublicApiRoutes.DownloadClient + "/torrents/info"
                        or PublicApiRoutes.DownloadClient + "/torrents/categories"
                        or "/health"
                        or "/healthz"
                || (route is null && data.GetTagItem("url.path") is string path && IsStaticAsset(path))
            )
                data.ActivityTraceFlags &= ~ActivityTraceFlags.Recorded;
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
