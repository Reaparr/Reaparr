using Serilog.Enrichers.Sensitive;
using Serilog.Sinks.OpenTelemetry;

namespace Reaparr.Logging;

public class LogConfig : SlimLogConfig
{
    private readonly IAppRuntimeInfo _appRuntimeInfo;
    private readonly IPathProvider _pathProvider;
    private readonly IAppBuildInfo _appBuildInfo;

    protected LogConfig(IAppRuntimeInfo appRuntimeInfo, IPathProvider pathProvider, IAppBuildInfo appBuildInfo)
    {
        ArgumentNullException.ThrowIfNull(pathProvider);
        _appRuntimeInfo = appRuntimeInfo;
        _pathProvider = pathProvider;
        _appBuildInfo = appBuildInfo;
    }

    /// <summary>
    /// Provides a base configuration with console and debug sinks, and allows for extension by derived classes (e.g. to add file or Seq sinks).
    /// </summary>
    /// <param name="minimumLogLevel">The global minimum log level used before sink-specific filtering.</param>
    /// <returns></returns>
    protected override LoggerConfiguration GetBaseConfiguration(LogEventLevel minimumLogLevel = LogEventLevel.Debug)
    {
        var config = base.GetBaseConfiguration(minimumLogLevel);

        // Do not mask data when debugging
        if (!_appRuntimeInfo.IsUnmasked)
        {
            config.Enrich.WithSensitiveDataMasking(options =>
            {
                options.MaskingOperators.Clear();
                options.MaskingOperators = [new EmailAddressMaskingOperator(), new UrlMaskingOperator()];
                string[] sensitiveProperties =
                [
                    "AccountId",
                    "account_id",
                    "ActiveAccountId",
                    "AccountName",
                    "Account",
                    "PlexAccount",
                    "PlexAccountId",
                    "PlexAccountIds",
                    "PlexAccountName",
                    "PlexAccountDisplayName",
                    "PlexId",
                    "Uuid",
                    "ClientId",
                    "Email",
                    "UserName",
                    "DisplayName",
                    "AuthToken",
                    "PlexAuthToken",
                    "ManualAuthenticationToken",
                    "AuthenticationToken",
                    "CustomAuthenticationToken",
                    "VerificationCode",
                    "Password",
                    "PublicAddress",
                    "PlexServerConnectionUrl",
                    "PlexServerConnection",
                    "PlexServerStatus",
                    "DownloadUrl",
                    "AccessToken",
                    "RefreshToken",
                    "Token",
                    "ApiKey",
                    "ArrApiKey",
                    "QBittorrentApiKey",
                    "TorznabApiKey",
                    "Authorization",
                    "SID",
                    "MachineIdentifier",
                ];

                foreach (var property in sensitiveProperties)
                {
                    options.MaskProperties.Add(MaskProperty.WithDefaults(property));
                }
            });
        }

        return config;
    }

    protected virtual bool IsTelemetryLogExportEnabled => false;

    /// <summary>
    /// Provides an extended sink configuration with file, Seq, and telemetry sinks.
    /// </summary>
    /// <param name="minimumLogLevel">The global minimum log level used before sink-specific filtering.</param>
    protected virtual LoggerConfiguration GetExtendedConfiguration(LogEventLevel minimumLogLevel = LogEventLevel.Debug)
    {
        var config = GetBaseConfiguration(minimumLogLevel).Enrich.WithProperty("AppRunId", _appRuntimeInfo.AppRunId);

        if (_appBuildInfo.HasValidTelemetry)
        {
            // Apply exclusions before masking can hide account text in a structured property.
            var isProgress = Serilog.Filters.Matching.WithProperty("DownloadProgress", true);
            config.WriteTo.Conditional(
                entry =>
                    IsTelemetryLogExportEnabled && !isProgress(entry) && !PostHogLogEnricher.HasAccountFreeText(entry),
                sink =>
                    sink.Logger(telemetry =>
                    {
                        telemetry.Enrich.With(PostHogLogEnricher.Instance);
                        if (!_appRuntimeInfo.IsUnmasked)
                            telemetry.Enrich.WithSensitiveDataMasking(PostHogLogEnricher.ConfigureMasking);

                        telemetry.WriteTo.OpenTelemetry(
                            options =>
                            {
                                options.Endpoint = null;
                                options.LogsEndpoint = $"{_appBuildInfo.TelemetryHost.TrimEnd('/')}/i/v1/logs";
                                options.TracesEndpoint = null;
                                options.Protocol = OtlpProtocol.HttpProtobuf;
                                options.Headers["Authorization"] = $"Bearer {_appBuildInfo.TelemetryProjectToken}";
                                options.IncludedData =
                                    IncludedData.MessageTemplateTextAttribute
                                    | IncludedData.TraceIdField
                                    | IncludedData.SpanIdField
                                    | IncludedData.SpecRequiredResourceAttributes;
                                var host = _appBuildInfo.GetHostPlatform(_appRuntimeInfo);
                                options.ResourceAttributes = new Dictionary<string, object>
                                {
                                    ["service.name"] = "reaparr",
                                    ["service.version"] = _appBuildInfo.InformationalVersion,
                                    ["release_channel"] = _appBuildInfo.GetReleaseChannel(),
                                    ["operating_system"] = _appBuildInfo.CurrentOS.ToString(),
                                    ["runtime_platform"] = _appBuildInfo.RuntimeMode,
                                    ["host_platform"] = host.Platform,
                                    ["host_platform_source"] = host.Source,
                                    ["runtime_environment"] = _appRuntimeInfo.DotnetEnvironment,
                                    ["runtime_identifier"] = _appBuildInfo.RuntimeIdentifier,
                                    ["application_id"] = _appRuntimeInfo.AppRunId,
                                };
                            },
                            ignoreEnvironment: true
                        );
                    })
            );
        }

        if (!string.IsNullOrEmpty(_appRuntimeInfo.SEQ_Url))
            config = config.WriteTo.Seq(
                _appRuntimeInfo.SEQ_Url,
                apiKey: !string.IsNullOrEmpty(_appRuntimeInfo.SEQ_ApiKey) ? _appRuntimeInfo.SEQ_ApiKey : null,
                restrictedToMinimumLevel: minimumLogLevel
            );

        return config.WriteTo.File(
            FileTemplate, // This should always be plain file as not to log ASCII characters
            Path.Combine(_pathProvider.LogsDirectory, "log.txt"),
            restrictedToMinimumLevel: minimumLogLevel,
            rollingInterval: RollingInterval.Day,
            rollOnFileSizeLimit: true,
            retainedFileCountLimit: 7
        );
    }

    public override Logger GetLogger(LogEventLevel minimumLogLevel = LogEventLevel.Debug) =>
        GetExtendedConfiguration(minimumLogLevel).CreateLogger();

    private sealed class PostHogLogEnricher : ILogEventEnricher
    {
        public static readonly PostHogLogEnricher Instance = new();

        private PostHogLogEnricher() { }

        internal static void ConfigureMasking(SensitiveDataEnricherOptions options)
        {
            // The parent logger already applies the email and URL operators. Match exact keys here
            // so caller metadata such as LogFileName and LogMethodName remains searchable.
            options.MaskingOperators.Clear();
            string[] properties =
            [
                "Title",
                "FullTitle",
                "MediaTitle",
                "MovieTitle",
                "TvShowTitle",
                "SeasonTitle",
                "EpisodeTitle",
                "DownloadTaskTitle",
                "DownloadTaskFullTitle",
                "NextDownloadTaskFullTitle",
                "FileName",
                "MediaFileName",
                "DownloadTaskFileName",
                "TorrentFileName",
                "ConfigFileName",
                "Path",
                "FilePath",
                "SourcePath",
                "DestinationPath",
                "TargetPath",
                "PlainPath",
                "ReapTempPath",
                "DownloadFilePath",
                "DirectoryPath",
                "Directory",
                "DownloadDirectory",
                "DestinationDirectory",
                "DirectoryEntries",
                "MetaDataPath",
                "DatabasePath",
                "DatabaseFilePath",
                "DbBackUpPath",
                "BinaryPath",
                "Arguments",
                "WorkingDirectory",
                "ConfigDirectory",
                "Location",
                "OperationPath",
                "RequestPath",
                "EndpointPath",
                "JsonExcerpt",
                "Query",
                "Search",
                "SearchTerm",
                "SearchQuery",
                "Filter",
                "Having",
                "Name",
                "PlexLibraryTitle",
                "PlexLibraryName",
                "LibraryName",
                "PlexServerName",
                "ServerName",
                "ServerAlias",
                "Alias",
                "IntegrationName",
                "Url",
                "Uri",
                "BaseUrl",
                "IntegrationUrl",
                "RadarrBaseUrl",
                "SonarrBaseUrl",
                "ReaparrBaseUrl",
                "HeaderValue",
                "UserAgent",
            ];

            foreach (var property in properties)
                options.MaskProperties.Add(MaskProperty.WithDefaults(property));
        }

        // Structured values follow IsUnmasked. Pre-rendered messages and exceptions have no property to mask.
        internal static bool HasAccountFreeText(LogEvent entry)
        {
            if (entry.Exception is { } error && PlexAccountPrivacy.ContainsAccountData(error))
                return true;

            if (
                PlexAccountPrivacy.ContainsAccountData(entry.MessageTemplate.Text)
                && !entry.MessageTemplate.Tokens.Any(token => token is Serilog.Parsing.PropertyToken)
            )
                return true;

            foreach (var value in entry.Properties.Values)
                if (value is ScalarValue { Value: string text } && PlexAccountPrivacy.ContainsAccountData(text))
                    return true;

            return false;
        }

        public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory)
        {
            logEvent.RemovePropertyIfPresent(FilePath);
            logEvent.RemovePropertyIfPresent("AppRunId");
            logEvent.RemovePropertyIfPresent("ConnectionId");
            logEvent.RemovePropertyIfPresent("quartz.scheduler.name");
            logEvent.RemovePropertyIfPresent("quartz.scheduler.id");
            if (logEvent.Properties.ContainsKey("RequestPath"))
                logEvent.RemovePropertyIfPresent("EndpointPath");
            if (logEvent.Properties.TryGetValue("Query", out var query) && query is SequenceValue { Elements.Count: 0 })
                logEvent.RemovePropertyIfPresent("Query");
            if (
                logEvent.Properties.TryGetValue("sessionId", out var session)
                && session is ScalarValue { Value: null or "" }
            )
                logEvent.RemovePropertyIfPresent("sessionId");
        }
    }
}
