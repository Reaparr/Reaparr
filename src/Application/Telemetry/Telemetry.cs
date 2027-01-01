using PostHog;
using Serilog.Context;
using Serilog.Core.Enrichers;

namespace Reaparr.Application;

public sealed partial class Telemetry : ITelemetry, IDisposable
{
    private static readonly Dictionary<string, object> _emptyProperties = [];
    private static readonly JsonSerializerOptions _settingsJsonOptions = new(
        DefaultJsonSerializerOptions.ConfigStandard
    )
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    private readonly IPostHogClient _client;
    private readonly IAppBuildInfo _appBuildInfo;
    private readonly IAppRuntimeInfo _appRuntimeInfo;
    private readonly (string Platform, string Source) _host;
    private readonly IUserService _userService;
    private readonly ActivitySource _activitySource;
    private readonly IUserSettings _settings;
    private readonly SemaphoreSlim _identityGate = new(1, 1);
    private volatile string _telemetryId = string.Empty;
    private volatile bool _disposed;
    private string _telemetryName = string.Empty;
    private IDisposable? _settingsSubscription;

    private bool CanTransmit => _appBuildInfo.HasValidTelemetry && !_appRuntimeInfo.IsTelemetryDisabled;

    private bool HasConsent => !_disposed && CanTransmit && _settings.GeneralSettings.ShareUsageAndErrorReports;

    /// <inheritdoc/>
    public bool IsEnabled => HasConsent && !string.IsNullOrEmpty(_telemetryId);

    /// <inheritdoc/>
    public bool ShouldExportTrace(Activity activity) =>
        IsEnabled
        || (
            activity.Status == ActivityStatusCode.Error
            && activity.OperationName == nameof(TelemetryActivity.Startup)
            && activity.GetCustomProperty(TelemetryProtocol.StartupSettingsLoaded) is true
            && HasConsent
        );

    /// <inheritdoc/>
    public bool IsDisabledByEnvironment => _appRuntimeInfo.IsTelemetryDisabled;

    /// <inheritdoc/>
    public string? DistinctId => IsEnabled ? _telemetryId : null;

    /// <summary>
    /// Creates the native telemetry facade; identity loading and settings publication wait until initialization.
    /// </summary>
    public Telemetry(
        IPostHogClient client,
        IAppBuildInfo appBuildInfo,
        IAppRuntimeInfo appRuntimeInfo,
        IUserService userService,
        ActivitySource activitySource,
        IUserSettings settings
    )
    {
        _client = client;
        _appBuildInfo = appBuildInfo;
        _appRuntimeInfo = appRuntimeInfo;
        _host = appBuildInfo.GetHostPlatform(appRuntimeInfo);
        _userService = userService;
        _activitySource = activitySource;
        _settings = settings;
    }

    /// <summary>
    /// Loads the existing account identity after boot readiness, publishes current settings, and observes later changes.
    /// Disabled and unconfigured installations skip identity lookup; unavailable identities skip SDK work.
    /// </summary>
    public async Task InitializeAsync()
    {
        if (!HasConsent || !string.IsNullOrEmpty(_telemetryId))
            return;

        var initializationResult = await Result.Try(async Task () =>
        {
            if (!await LoadIdentityAsync() || _disposed)
                return;

            PublishSettings(changed: false);
            _settingsSubscription ??= _settings.SettingsUpdated.Subscribe(_ => PublishSettings(changed: true));
        });
        initializationResult.LogIfFailed();
    }

    private async Task<bool> LoadIdentityAsync()
    {
        if (!string.IsNullOrEmpty(_telemetryId))
            return true;

        await _identityGate.WaitAsync();
        try
        {
            if (!string.IsNullOrEmpty(_telemetryId))
                return true;

            var id = await _userService.GetTelemetryId();
            if (string.IsNullOrEmpty(id))
                return false;

            _telemetryName = TelemetryNicknameGenerator.Generate(id);
            _telemetryId = id;
            return true;
        }
        finally
        {
            _identityGate.Release();
        }
    }

    /// <inheritdoc/>
    public void InstallationCompleted() => Capture(TelemetryEvent.InstallationCompleted, []);

    /// <inheritdoc/>
    public void SetupCompleted() => Capture(TelemetryEvent.SetupCompleted, []);

    /// <inheritdoc/>
    public async Task SetTelemetryEnabledAsync(bool enabled)
    {
        if (IsDisabledByEnvironment || enabled == _settings.GeneralSettings.ShareUsageAndErrorReports)
            return;

        _settings.GeneralSettings.ShareUsageAndErrorReports = enabled;

        if (!CanTransmit || _disposed)
            return;

        var reportResult = await Result.Try(async Task () =>
        {
            if (!await LoadIdentityAsync() || _disposed)
                return;

            var accepted = CaptureCore(
                enabled ? nameof(TelemetryEvent.TelemetryEnabled) : nameof(TelemetryEvent.TelemetryDisabled),
                [],
                new Dictionary<string, object> { [TelemetryProfileProperty.TelemetryEnabled] = enabled },
                exception: null
            );
            // Start the SDK flush now, but never hold the settings response open for the network.
            if (accepted)
                _ = FlushPreferenceChangeAsync();

            if (enabled)
                _settingsSubscription ??= _settings.SettingsUpdated.Subscribe(_ => PublishSettings(changed: true));
        });
        reportResult.LogIfFailed();
    }

    private async Task FlushPreferenceChangeAsync()
    {
        var flushResult = await Result.Try(_client.FlushAsync);
        flushResult.LogIfFailed();
    }

    /// <summary>
    /// Returns the browser bootstrap when telemetry is configured and startup identity loading succeeded.
    /// </summary>
    public BrowserTelemetryBootstrapDTO? GetBrowserBootstrap()
    {
        if (!IsEnabled)
            return null;

        return new BrowserTelemetryBootstrapDTO
        {
            ApiHost = _appBuildInfo.TelemetryHost,
            ProjectToken = _appBuildInfo.TelemetryProjectToken,
            DistinctId = _telemetryId,
            ReleaseVersion = _appBuildInfo.InformationalVersion,
            BuildDate = _appBuildInfo.BuildDate,
            ReleaseChannel = _appBuildInfo.GetReleaseChannel(),
            RuntimeEnvironment = _appRuntimeInfo.DotnetEnvironment,
            RuntimeMode = _appBuildInfo.RuntimeMode,
            RuntimeIdentifier = _appBuildInfo.RuntimeIdentifier,
            Platform = _appBuildInfo.CurrentOS.ToString(),
        };
    }

    /// <summary>
    /// Sends the original exception through native error tracking with the operation and current trace/session context.
    /// </summary>
    public void CaptureException(Exception exception, TelemetryActivity operation) =>
        CaptureException(exception, operation, null);

    private void CaptureException(Exception exception, TelemetryActivity operation, CallerLocation? callerLocation)
    {
        var properties = new Dictionary<string, object> { [TelemetryProperty.Stage] = operation.ToString() };
        if (callerLocation is { } caller)
        {
            properties[TelemetryProperty.CallerFile] = caller.File;
            properties[TelemetryProperty.CallerMember] = caller.Member;
            properties[TelemetryProperty.CallerLine] = caller.Line;
        }
        Capture(TelemetryProtocol.ExceptionEvent, properties, exception: exception);
    }

    /// <summary>
    /// Marks failed operation spans and captures exceptional errors, including nested causes, unless the result is cancelled.
    /// Expected domain failures do not become error-tracking exceptions.
    /// </summary>
    public void CaptureErrors(ResultBase result, TelemetryActivity operation)
    {
        if (!IsEnabled || !result.IsFailed)
            return;

        var cancelled = result.IsCancelled;
        Activity.Current?.SetStatus(cancelled ? ActivityStatusCode.Unset : ActivityStatusCode.Error);
        if (cancelled)
            return;

        // HasError stops at the first matching level. Merged results can also share causes.
        HashSet<Exception>? captured = null;
        foreach (var reason in result.Reasons)
            if (reason is IError error)
                CaptureError(error);

        void CaptureError(IError error)
        {
            if (
                error is IExceptionalError exceptional
                && (captured ??= new(ReferenceEqualityComparer.Instance)).Add(exceptional.Exception)
            )
                CaptureException(exceptional.Exception, operation, (exceptional as ExceptionalError)?.Caller);

            foreach (var cause in error.Reasons)
                CaptureError(cause);
        }
    }

    /// <summary>
    /// Captures an unexpected request exception with the HTTP method and matched route supplied by middleware.
    /// </summary>
    public void HttpRequestFailed(Exception exception, string method, string? route)
    {
        var properties = new Dictionary<string, object> { [TelemetryProperty.HttpMethod] = method };
        if (route is not null)
            properties[TelemetryProperty.HttpRoute] = route.Contains(
                ApiRoutes.PlexAccountController,
                StringComparison.OrdinalIgnoreCase
            )
                ? ApiRoutes.PlexAccountController
                : route;
        Capture(TelemetryProtocol.ExceptionEvent, properties, exception: exception);
    }

    /// <summary>
    /// Enriches the current request activity and scoped logs with the cached identity and optional browser session.
    /// </summary>
    /// <returns>The log-context scope to dispose in the request owner, or null when telemetry is not admitted.</returns>
    public IDisposable? BeginRequest(string? sessionId)
    {
        if (!IsEnabled)
            return null;

        var activity = Activity.Current;
        var previousIdentity = activity?.GetTagItem(TelemetryProtocol.DistinctIdTag);
        var previousName = activity?.GetTagItem(TelemetryProperty.TelemetryName);
        var previousSession = activity?.GetTagItem(TelemetryProtocol.SessionIdTag);
        Activity.Current?.SetTag(TelemetryProtocol.DistinctIdTag, _telemetryId);
        Activity.Current?.SetTag(TelemetryProperty.TelemetryName, _telemetryName);
        Activity.Current?.SetTag(TelemetryProtocol.SessionIdTag, sessionId);
        var logContext = LogContext.Push(
            new PropertyEnricher(TelemetryProtocol.DistinctIdTag, _telemetryId),
            new PropertyEnricher(TelemetryProperty.TelemetryName, _telemetryName),
            new PropertyEnricher(TelemetryProtocol.SessionIdTag, sessionId)
        );
        return new RequestTelemetryScope(activity, previousIdentity, previousName, previousSession, logContext);
    }

    /// <summary>
    /// Starts a consumer span from serialized job context and enriches logs with the session and Quartz execution identity.
    /// Unparented jobs are isolated from the scheduler's ambient activity.
    /// </summary>
    /// <returns>A scope restoring the previous activity and log context on disposal, or null when telemetry is not admitted.</returns>
    public IDisposable? BeginJob(
        TelemetryActivity operation,
        (ActivityContext Parent, string? SessionId, string JobKey, string FireInstanceId) context
    )
    {
        if (!IsEnabled)
            return null;

        // An unparented worker must not inherit the scheduler's ambient activity.
        var previous = Activity.Current;
        Activity.Current = null;
        var activity = StartActivityCore(
            operation,
            context.Parent,
            new ActivityTagsCollection
            {
                [TelemetryProtocol.SessionIdTag] = context.SessionId,
                [TelemetryProperty.JobName] = context.JobKey,
                [TelemetryProperty.FireInstanceId] = context.FireInstanceId,
            },
            ActivityKind.Consumer
        );
        var logContext = LogContext.Push(
            new PropertyEnricher(TelemetryProtocol.DistinctIdTag, _telemetryId),
            new PropertyEnricher(TelemetryProperty.TelemetryName, _telemetryName),
            new PropertyEnricher(TelemetryProtocol.SessionIdTag, context.SessionId),
            new PropertyEnricher(TelemetryProperty.JobName, context.JobKey),
            new PropertyEnricher(TelemetryProperty.FireInstanceId, context.FireInstanceId)
        );
        return new JobTelemetryScope(activity, previous, logContext);
    }

    /// <inheritdoc/>
    public IDisposable? BeginDownloadQueueCheck(ActivityContext parent, string? sessionId, int serverId)
    {
        if (!IsEnabled)
            return null;

        var previous = Activity.Current;
        Activity.Current = null;
        var activity = StartActivityCore(TelemetryActivity.DownloadQueueCheck, parent, kind: ActivityKind.Consumer);
        activity?.SetTag(TelemetryProperty.ServerId, serverId);
        activity?.SetTag(TelemetryProtocol.SessionIdTag, sessionId);
        var logContext = LogContext.Push(
            new PropertyEnricher(TelemetryProtocol.DistinctIdTag, _telemetryId),
            new PropertyEnricher(TelemetryProperty.TelemetryName, _telemetryName),
            new PropertyEnricher(TelemetryProtocol.SessionIdTag, sessionId),
            new PropertyEnricher(TelemetryProperty.ServerId, serverId)
        );
        return new JobTelemetryScope(activity, previous, logContext);
    }

    /// <summary>
    /// Starts an internal operation span using native activity context without adding a product-analytics event.
    /// </summary>
    public Activity? StartActivity(TelemetryActivity operation, ActivityContext parentContext = default) =>
        StartActivityCore(operation, parentContext);

    /// <summary>
    /// Creates a native span with build eligibility, cached identity, and session inheritance from in-process parents.
    /// </summary>
    /// <returns>The sampled activity, or null when telemetry is not admitted or no listener creates a span.</returns>
    private Activity? StartActivityCore(
        TelemetryActivity operation,
        ActivityContext parentContext = default,
        IEnumerable<KeyValuePair<string, object?>>? tags = null,
        ActivityKind kind = ActivityKind.Internal
    )
    {
        if (!IsEnabled)
            return null;

        var activity = _activitySource.StartActivity(operation.ToString(), kind, parentContext, tags);
        activity?.SetTag(TelemetryProtocol.DistinctIdTag, _telemetryId);
        activity?.SetTag(TelemetryProperty.TelemetryName, _telemetryName);
        if (GetActivityTag(activity?.Parent, TelemetryProtocol.SessionIdTag) is { } sessionId)
            activity?.SetTag(TelemetryProtocol.SessionIdTag, sessionId);
        return activity;
    }

    /// <summary>
    /// Maps results to telemetry outcomes: cancellation takes precedence, exceptional failures differ from rejection,
    /// and successful operations can explicitly report no work. Shared Result helpers supply the underlying predicates.
    /// </summary>
    private static string Outcome(ResultBase result, bool noOp = false) =>
        (
            result.IsCancelled ? TelemetryOutcome.Cancelled
            : result.IsFailed
                ? result.HasError<ExceptionalError>() ? TelemetryOutcome.Failed
                    : TelemetryOutcome.Rejected
            : noOp ? TelemetryOutcome.NoOp
            : TelemetryOutcome.Succeeded
        ).ToString();

    private bool Capture(TelemetryEvent eventName, Dictionary<string, object> properties) =>
        Capture(eventName.ToString(), properties);

    /// <summary>
    /// Enriches a payload and submits analytics, person properties, or an original exception through the native SDK.
    /// SDK admission failures stay inside this boundary and do not affect business operations.
    /// </summary>
    /// <returns>Whether the SDK accepted the payload; false also covers unconfigured builds, unavailable startup identities, and admission exceptions.</returns>
    private bool Capture(
        string eventName,
        Dictionary<string, object> properties,
        Dictionary<string, object>? personProperties = null,
        Exception? exception = null
    ) => IsEnabled && CaptureCore(eventName, properties, personProperties, exception);

    private bool CaptureCore(
        string eventName,
        Dictionary<string, object> properties,
        Dictionary<string, object>? personProperties,
        Exception? exception
    )
    {
        // Native SDK admission is best effort and must not change the business result.
        var captureResult = Result.Try(() =>
        {
            properties[TelemetryProtocol.ProcessPersonProfile] = true;
            properties[TelemetryProperty.TelemetryName] = _telemetryName;
            properties.TryAdd(TelemetryProperty.Origin, TelemetryProtocol.BackendOrigin);
            properties[TelemetryProtocol.ReleaseChannel] = _appBuildInfo.GetReleaseChannel();
            properties[TelemetryProtocol.RuntimeEnvironment] = _appRuntimeInfo.DotnetEnvironment;
            properties[TelemetryProperty.ReleaseVersion] = _appBuildInfo.InformationalVersion;
            properties[TelemetryProperty.BuildDate] = _appBuildInfo.BuildDate;
            properties[TelemetryProperty.RuntimeMode] = _appBuildInfo.RuntimeMode;
            properties[TelemetryProperty.Platform] = _appBuildInfo.CurrentOS.ToString();
            properties[TelemetryProperty.HostPlatform] = _host.Platform;
            properties[TelemetryProperty.HostPlatformSource] = _host.Source;
            if (personProperties is not null)
            {
                personProperties[TelemetryProperty.HostPlatform] = _host.Platform;
                personProperties[TelemetryProperty.HostPlatformSource] = _host.Source;
            }
            properties[TelemetryProperty.RuntimeIdentifier] = _appBuildInfo.RuntimeIdentifier;
            properties[TelemetryProtocol.GeoIpDisable] = false;
            if (Activity.Current is { IdFormat: ActivityIdFormat.W3C } activity)
            {
                properties[TelemetryProtocol.TraceId] = activity.TraceId.ToHexString();
                properties[TelemetryProtocol.SpanId] = activity.SpanId.ToHexString();
                if (GetActivityTag(activity, TelemetryProtocol.SessionIdTag) is { } sessionId)
                    properties[TelemetryProtocol.SessionId] = sessionId;
            }

            if (exception is not null)
            {
                Activity.Current?.SetStatus(ActivityStatusCode.Error);
                AddExceptionDiagnostics(exception, properties);
                return _client.CaptureException(exception, _telemetryId, properties, groups: null, flags: null);
            }

            return personProperties is null
                ? _client.Capture(_telemetryId, eventName, properties, groups: null, flags: null)
                : _client.Capture(
                    _telemetryId,
                    eventName,
                    properties,
                    personPropertiesToSet: personProperties,
                    personPropertiesToSetOnce: _emptyProperties
                );
        });
        return captureResult is { IsSuccess: true, Value: true };
    }

    /// <summary>
    /// Projects current settings into person properties and, after a settings signal, a change event.
    /// Serialization is contained so a publication failure does not terminate the settings observer.
    /// </summary>
    private void PublishSettings(bool changed)
    {
        if (!IsEnabled)
            return;

        // Serialization belongs here too: an observer failure must not terminate SettingsUpdated.
        var settingsResult = Result.Try(() =>
        {
            var settings = JsonSerializer.SerializeToElement(_settings.ToDTO(), _settingsJsonOptions);
            var properties = new Dictionary<string, object> { [TelemetryProfileProperty.Name] = _telemetryName };
            foreach (var module in settings.EnumerateObject())
            foreach (var property in module.Value.EnumerateObject())
            {
                if (
                    property.Name is "activeAccountId" or "reverseProxyUrl" or "basePath" or "allowedProxyIps" or "data"
                )
                    continue;
                properties[$"{TelemetryProfileProperty.SettingsPrefix}{module.Name}.{property.Name}"] = property.Value;
            }

            properties[TelemetryProfileProperty.HasDownloadSchedule] = _settings
                .DownloadManagerSettings
                .DownloadSchedule
                .Enabled;
            properties[TelemetryProfileProperty.HasServerScheduleOverride] = _settings.ServerSettings.Data.Any(x =>
                x.DownloadSchedule?.Enabled == true
            );
            properties[$"{TelemetryProfileProperty.SettingsPrefix}serverSettings.data"] =
                JsonSerializer.SerializeToElement(
                    _settings.ServerSettings.Data.Select(x => new { x.AllowStreamDownloader, x.DownloadSchedule }),
                    _settingsJsonOptions
                );
            properties[$"{TelemetryProfileProperty.SettingsPrefix}networkSettings.hasReverseProxyUrl"] =
                !string.IsNullOrWhiteSpace(_settings.NetworkSettings.ReverseProxyUrl);
            properties[$"{TelemetryProfileProperty.SettingsPrefix}networkSettings.hasBasePath"] =
                !string.IsNullOrWhiteSpace(_settings.NetworkSettings.BasePath);
            properties[$"{TelemetryProfileProperty.SettingsPrefix}networkSettings.allowedProxyIpCount"] = _settings
                .NetworkSettings
                .AllowedProxyIps
                .Count;

            var header = _settings.AuthenticationSettings.HeaderAuthentication;
            properties[TelemetryProfileProperty.HeaderAuthentication] = JsonSerializer.SerializeToElement(
                new
                {
                    header.Enabled,
                    header.MappingType,
                    TrustedProxyCount = header.TrustedProxies.Count,
                    header.EnableLogging,
                    header.MaxHeaderLength,
                    header.RequireHttps,
                },
                _settingsJsonOptions
            );
            // Keep each run searchable after the next startup replaces the profile's application ID.
            if (!changed)
                properties[TelemetryProtocol.ApplicationId] = _appRuntimeInfo.AppRunId;

            var eventProperties = new Dictionary<string, object>(properties);
            if (!changed)
                AddStartupProfileProperties(properties);

            return Capture(
                changed ? nameof(TelemetryEvent.SettingsChanged) : TelemetryProtocol.ProfileEvent,
                eventProperties,
                properties
            );
        });
        settingsResult.LogIfFailed();
    }

    private void AddStartupProfileProperties(Dictionary<string, object> properties)
    {
        properties[TelemetryProfileProperty.TelemetryEnabled] = true;
        properties[TelemetryProfileProperty.Runtime] = new Dictionary<string, object>
        {
            [EnvKeys.Puid] = _appRuntimeInfo.PUID,
            [EnvKeys.Pgid] = _appRuntimeInfo.PGID,
            [EnvKeys.DotNetHttpPorts] = _appRuntimeInfo.AppPort,
            [EnvKeys.LogLevel] = _appRuntimeInfo.LogLevel.ToString(),
            [EnvKeys.DotNetEnvironment] = _appRuntimeInfo.DotnetEnvironment,
            [EnvKeys.LogEnvironmentVariables] = _appRuntimeInfo.ShouldLogEnvVars,
            [EnvKeys.IntegrationTestMode] = _appRuntimeInfo.IsIntegrationTestMode,
            [EnvKeys.DesktopEmbeddedDisabled] = _appRuntimeInfo.IsDesktopEmbeddedDisabled,
            [EnvKeys.Unmasked] = _appRuntimeInfo.IsUnmasked,
            [EnvKeys.DisableAuthentication] = _appRuntimeInfo.IsAuthenticationDisabled,
            [EnvKeys.ReaparrDataPath] = _appRuntimeInfo.DataPath ?? string.Empty,
            [EnvKeys.ReaparrConfigPath] = _appRuntimeInfo.ConfigPath ?? string.Empty,
            [EnvKeys.ReaparrDownloadsPath] = _appRuntimeInfo.DownloadsPath ?? string.Empty,
            [EnvKeys.ReaparrMoviesPath] = _appRuntimeInfo.MoviesPath ?? string.Empty,
            [EnvKeys.ReaparrTvShowsPath] = _appRuntimeInfo.TvShowsPath ?? string.Empty,
            [EnvKeys.ReaparrMusicPath] = _appRuntimeInfo.MusicPath ?? string.Empty,
            [EnvKeys.ReaparrPhotosPath] = _appRuntimeInfo.PhotosPath ?? string.Empty,
            [EnvKeys.ReaparrOtherPath] = _appRuntimeInfo.OtherPath ?? string.Empty,
            [EnvKeys.ReaparrGamesPath] = _appRuntimeInfo.GamesPath ?? string.Empty,
            [EnvKeys.AppImage] = _appRuntimeInfo.AppImage ?? string.Empty,
            [EnvKeys.AuthHeaderTokenName] = _appRuntimeInfo.HeaderAuthTokenName,
            [EnvKeys.SeqUrl] =
                Uri.TryCreate(_appRuntimeInfo.SEQ_Url, UriKind.Absolute, out var seqUri)
                && seqUri.Scheme is "http" or "https"
                    ? seqUri.GetComponents(UriComponents.SchemeAndServer, UriFormat.UriEscaped)
                    : string.Empty,
        };

        properties[TelemetryProfileProperty.BuildTime] = new Dictionary<string, object>
        {
            ["version"] = _appBuildInfo.Version,
            ["informational_version"] = _appBuildInfo.InformationalVersion,
            [TelemetryProperty.BuildDate] = _appBuildInfo.BuildDate,
            [TelemetryProtocol.ReleaseChannel] = _appBuildInfo.GetReleaseChannel(),
            [TelemetryProperty.RuntimeMode] = _appBuildInfo.RuntimeMode,
            [TelemetryProperty.RuntimeIdentifier] = _appBuildInfo.RuntimeIdentifier,
            [TelemetryProperty.Platform] = _appBuildInfo.CurrentOS.ToString(),
        };
    }

    /// <summary>
    /// Finds the nearest string-valued tag on an activity or its in-process parents for session correlation.
    /// </summary>
    internal static string? GetActivityTag(Activity? activity, string name)
    {
        for (var current = activity; current is not null; current = current.Parent)
            if (current.GetTagItem(name) is string value)
                return value;
        return null;
    }

    /// <summary>Close admission before the container disposes and drains the injected native SDK.</summary>
    public void Dispose()
    {
        _disposed = true;
        _settingsSubscription?.Dispose();
        _settingsSubscription = null;
    }

    private sealed class RequestTelemetryScope(
        Activity? activity,
        object? previousIdentity,
        object? previousName,
        object? previousSession,
        IDisposable logContext
    ) : IDisposable
    {
        public void Dispose()
        {
            logContext.Dispose();
            activity?.SetTag(TelemetryProtocol.DistinctIdTag, previousIdentity);
            activity?.SetTag(TelemetryProperty.TelemetryName, previousName);
            activity?.SetTag(TelemetryProtocol.SessionIdTag, previousSession);
        }
    }

    private sealed class JobTelemetryScope : IDisposable
    {
        private readonly Activity? _activity;
        private readonly Activity? _previous;
        private readonly IDisposable _logContext;

        /// <summary>Owns the job activity and log scope together with the ambient activity to restore.</summary>
        public JobTelemetryScope(Activity? activity, Activity? previous, IDisposable logContext)
        {
            _activity = activity;
            _previous = previous;
            _logContext = logContext;
        }

        /// <summary>Releases job log/span context and restores the activity that preceded execution.</summary>
        public void Dispose()
        {
            _logContext.Dispose();
            _activity?.Dispose();
            Activity.Current = _previous;
        }
    }
}
