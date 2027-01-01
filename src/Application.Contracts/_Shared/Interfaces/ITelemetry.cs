using System.Diagnostics;

namespace Reaparr.Application.Contracts;

public partial interface ITelemetry
{
    /// <summary>Whether telemetry is active (configured, not disabled by environment, enabled by settings, and identity loaded).</summary>
    bool IsEnabled { get; }

    /// <summary>Startup failures after settings load can be reported before the database provides an identity.</summary>
    bool ShouldExportTrace(Activity activity);

    /// <summary>Whether the environment prevents both collection and preference changes.</summary>
    bool IsDisabledByEnvironment { get; }

    /// <summary>The account UUID available to telemetry while active.</summary>
    string? DistinctId { get; }

    /// <summary>
    /// Initializes telemetry for the current application.
    /// </summary>
    Task InitializeAsync();

    /// <summary>
    /// Records a successful first boot after creating the application account.
    /// </summary>
    void InstallationCompleted();

    /// <summary>Records the saved transition out of first-time setup.</summary>
    void SetupCompleted();

    /// <summary>
    /// Updates the saved telemetry preference when permitted by the environment and reports any transition.
    /// </summary>
    Task SetTelemetryEnabledAsync(bool enabled);

    /// <summary>
    /// Returns the browser telemetry bootstrap from embedded build metadata and the cached startup identity.
    /// </summary>
    BrowserTelemetryBootstrapDTO? GetBrowserBootstrap();

    /// <summary>
    /// Records an exception for the specified operation.
    /// </summary>
    void CaptureException(Exception exception, TelemetryActivity operation);

    /// <summary>
    /// Records telemetry for errors in a result.
    /// </summary>
    void CaptureErrors(ResultBase result, TelemetryActivity operation);

    /// <summary>
    /// Records a failed HTTP request.
    /// </summary>
    void HttpRequestFailed(Exception exception, string method, string? route);

    /// <summary>
    /// Enriches the current request activity and scoped logs with the cached identity and optional browser session.
    /// </summary>
    IDisposable? BeginRequest(string? sessionId);

    /// <summary>
    /// Begins telemetry scope for a background job.
    /// </summary>
    IDisposable? BeginJob(
        TelemetryActivity operation,
        (ActivityContext Parent, string? SessionId, string JobKey, string FireInstanceId) context
    );

    /// <summary>Restores the context of one queued server check, independent of the worker's lifetime.</summary>
    IDisposable? BeginDownloadQueueCheck(ActivityContext parent, string? sessionId, int serverId);

    /// <summary>
    /// Starts a telemetry activity with an optional parent.
    /// </summary>
    Activity? StartActivity(TelemetryActivity operation, ActivityContext parentContext = default);
}
