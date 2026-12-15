using Semver;

namespace Reaparr.Application;

/// <summary>
/// Dispatches <see cref="CheckForUpdatesCommand"/> on a recurring schedule.
/// Publishes update availability after background checks, keeping HTTP checks free of notification feedback.
/// </summary>
[DisallowConcurrentExecution]
public class CheckForUpdateJob : IJob
{
    private readonly ICommandExecutor _commandExecutor;
    private readonly ILogger _log;
    private readonly INotificationHubService _notificationHubService;
    private readonly INotificationIntegration _notificationIntegration;
    private readonly ITelemetry _telemetry;

    public static JobKey GetJobKey() => new(nameof(CheckForUpdateJob), nameof(CheckForUpdateJob));

    public CheckForUpdateJob(
        ILogger log,
        ICommandExecutor commandExecutor,
        INotificationHubService notificationHubService,
        INotificationIntegration notificationIntegration,
        ITelemetry telemetry
    )
    {
        _log = log.ForContext<CheckForUpdateJob>();
        _commandExecutor = commandExecutor;
        _notificationHubService = notificationHubService;
        _notificationIntegration = notificationIntegration;
        _telemetry = telemetry;
    }

    public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken = default)
    {
        using var telemetryScope = _telemetry.BeginJob(TelemetryActivity.UpdateCheck, context.GetTelemetryContext());

        _log.Here().Debug("Executing job: {JobName}", nameof(CheckForUpdateJob));

        // Jobs must not throw — Quartz would otherwise keep re-executing.
        var result = await Result.Try(async Task<Result<AppUpdateCheckResult>> () =>
        {
            var checkResult = await _commandExecutor.Send(new CheckForUpdatesCommand(), cancellationToken);
            if (checkResult.IsCancelledOrFailed)
                return checkResult;

            if (IsNewerVersion(checkResult.Value))
                _notificationIntegration.TrackReaparrUpdateAvailable(checkResult.Value);

            if (checkResult.Value.IsUpdateAvailable)
                await _notificationHubService.SendRefreshNotificationAsync(RefreshDataType.UpdateAvailable);

            return checkResult;
        });

        if (result.IsCancelled)
        {
            context.SetResult(JobStatus.Cancelled, result);
            result.LogWarning();
        }
        else if (result.IsFailed)
        {
            context.SetResult(JobStatus.Failed, result);
            if (IsTransientUpstreamFailure(result))
                result.LogWarning();
            else
            {
                result.LogError();
                _telemetry.CaptureErrors(result, TelemetryActivity.UpdateCheck);
            }
        }
    }

    private static bool IsTransientUpstreamFailure(ResultBase result) =>
        !result.HasError<ExceptionalError>()
        && (
            result.HasStatusCode(HttpCodes.Status408RequestTimeout)
            || result.HasStatusCode(HttpCodes.Status429TooManyRequests)
            || result.HasStatusCode(HttpCodes.Status500InternalServerError)
            || result.HasStatusCode(HttpCodes.Status502BadGateway)
            || result.HasStatusCode(HttpCodes.Status503ServiceUnavailable)
            || result.HasStatusCode(HttpCodes.Status504GatewayTimeout)
        );

    private static bool IsNewerVersion(AppUpdateCheckResult checkResult) =>
        checkResult.IsUpdateAvailable
        && SemVersion.TryParse(checkResult.CurrentVersion.TrimStart('v'), SemVersionStyles.Any, out var currentVersion)
        && SemVersion.TryParse(checkResult.NewestVersion.TrimStart('v'), SemVersionStyles.Any, out var newestVersion)
        && newestVersion.ComparePrecedenceTo(currentVersion) > 0;
}
