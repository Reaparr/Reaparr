using Microsoft.AspNetCore.SignalR;
using Reaparr.Application.Contracts;
using Serilog.Core;
using Serilog.Events;
using Serilog.Sinks.AspNetCore.App.SignalR.Extensions;

namespace Reaparr.AppHost;

/// <summary>
/// Serilog configuration that adds a SignalR sink to stream log events to connected clients, in addition to the base configuration (e.g. file sink).
/// </summary>
public class SignalRLogConfig : LogConfig, ILogEventSink, ILogEventEnricher, IDisposable
{
    private readonly ILogBufferService _logBuffer;
    private Logger? _signalRLogger;
    private volatile ITelemetry? _telemetry;
    private volatile LogEventProperty? _person;

    /// <summary>
    /// Initializes a new instance of <see cref="SignalRLogConfig"/> with the provided path provider and log buffer service.
    /// </summary>
    public SignalRLogConfig(
        IAppRuntimeInfo appRuntimeInfo,
        IPathProvider pathProvider,
        ILogBufferService logBuffer,
        IAppBuildInfo appBuildInfo
    )
        : base(appRuntimeInfo, pathProvider, appBuildInfo)
    {
        _logBuffer = logBuffer;
    }

    /// <inheritdoc/>
    protected override LoggerConfiguration GetExtendedConfiguration(
        LogEventLevel minimumLogLevel = LogEventLevel.Debug
    ) => base.GetExtendedConfiguration(minimumLogLevel).Enrich.With(this).WriteTo.Sink(_logBuffer).WriteTo.Sink(this);

    /// <inheritdoc/>
    public override Logger GetLogger(LogEventLevel minimumLogLevel = LogEventLevel.Debug) =>
        GetExtendedConfiguration(minimumLogLevel).CreateLogger();

    internal void AttachTelemetry(ITelemetry telemetry) => _telemetry = telemetry;

    /// <inheritdoc/>
    protected override bool IsTelemetryLogExportEnabled => _telemetry?.IsEnabled == true;

    /// <inheritdoc/>
    public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory)
    {
        if (_telemetry?.DistinctId is { } id && !logEvent.Properties.ContainsKey(TelemetryProtocol.DistinctIdTag))
        {
            var person = _person;
            if (person?.Value is not ScalarValue { Value: string current } || current != id)
                _person = person = propertyFactory.CreateProperty(TelemetryProtocol.DistinctIdTag, id);
            logEvent.AddPropertyIfAbsent(person);
        }
    }

    /// <summary>
    /// Attaches live SignalR forwarding without replacing the application logger or its sinks.
    /// Call after the DI container is built (i.e. after builder.Build()).
    /// </summary>
    public void AttachSignalR(WebApplication app, LogEventLevel minimumLogLevel) =>
        _signalRLogger = new LoggerConfiguration()
            .MinimumLevel.Is(minimumLogLevel)
            .WriteTo.SignalR<LogHub>(app.Services, (context, _, logEvent) =>
                context.Clients.All.SendAsync(nameof(ILogHubClient.LogEvent), logEvent.ToLiveLogEvent())
            )
            .CreateLogger();

    /// <inheritdoc/>
    public void Emit(LogEvent logEvent) => _signalRLogger?.Write(logEvent);

    /// <inheritdoc/>
    public void Dispose() => _signalRLogger?.Dispose();
}
