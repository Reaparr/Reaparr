namespace Reaparr.Application;

public sealed record InspectPlexServerJobPayload(IReadOnlyCollection<int> PlexServerIds);

/// <summary>
/// Executed on a new Plex Account to check all connections and refresh libraries.
/// </summary>
public class InspectPlexServerJob : IJob
{
    private readonly IReaparrDbContextFactory _dbContextFactory;
    private readonly INotificationHubService _notificationHubService;
    private readonly ILogger _log;
    private readonly ICommandExecutor _commandExecutor;
    private readonly ITelemetry _telemetry;

    public static JobKey GetJobKey(int plexServerId) =>
        new($"{nameof(InspectPlexServerJob)}_{plexServerId}", nameof(InspectPlexServerJob));

    public InspectPlexServerJob(
        ILogger log,
        ICommandExecutor commandExecutor,
        IReaparrDbContextFactory dbContextFactory,
        INotificationHubService notificationHubService,
        ITelemetry telemetry
    )
    {
        _log = log.ForContext<InspectPlexServerJob>();
        _commandExecutor = commandExecutor;
        _dbContextFactory = dbContextFactory;
        _notificationHubService = notificationHubService;
        _telemetry = telemetry;
    }

    public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken = default)
    {
        using var telemetryScope = _telemetry.BeginJob(
            TelemetryActivity.ServerInspection,
            context.GetTelemetryContext()
        );

        var payloadResult = context.GetRequiredPayload<InspectPlexServerJobPayload>();
        if (payloadResult.IsCancelledOrFailed)
        {
            context.SetResult(payloadResult.IsCancelled ? JobStatus.Cancelled : JobStatus.Failed, payloadResult);
            payloadResult.LogIfFailed();
            _telemetry.CaptureErrors(payloadResult, TelemetryActivity.ServerInspection);
            return;
        }

        var plexServerIds = payloadResult.Value.PlexServerIds;

        _log.Here()
            .Debug(
                "Executing job: {InspectPlexServerJobName} for {Count} servers",
                nameof(InspectPlexServerJob),
                plexServerIds.Count
            );

        var executionResult = await Result.Try(
            async Task<Result> () =>
            {
                var serverTasks = plexServerIds.Select(plexServerId =>
                    InspectPlexServer(plexServerId, cancellationToken)
                );
                var results = await Task.WhenAll(serverTasks);
                var terminalResults = results.Where(x => x.IsCancelledOrFailed).ToList();

                foreach (var result in terminalResults)
                {
                    result.LogIfFailed();
                    _telemetry.CaptureErrors(result, TelemetryActivity.ServerInspection);
                }

                if (terminalResults.Count == 0)
                {
                    _log.Here().Information("Successfully finished the inspection of {Count}", plexServerIds.Count);
                }
                else
                {
                    var terminalResult = terminalResults.FirstOrDefault(x => x.IsCancelled) ?? terminalResults.First();
                    var cancelled = terminalResult.IsCancelled;
                    var error = cancelled
                        ? terminalResult
                            .Errors.OfType<ExceptionalError>()
                            .First(x => x.Exception is OperationCanceledException)
                        : terminalResult.Errors.FirstOrDefault();
                    context.SetResult(cancelled ? JobStatus.Cancelled : JobStatus.Failed, error?.Message);
                }

                return Result.Ok();
            },
            exception =>
            {
                if (exception is OperationCanceledException && !cancellationToken.IsCancellationRequested)
                    return new Error(exception.Message).CausedBy(exception);

                return new ExceptionalError(exception);
            }
        );

        if (executionResult.IsCancelledOrFailed)
        {
            context.SetResult(executionResult.IsCancelled ? JobStatus.Cancelled : JobStatus.Failed, executionResult);
            executionResult.LogIfFailed();
            _telemetry.CaptureErrors(executionResult, TelemetryActivity.ServerInspection);
        }
    }

    private async Task<Result> InspectPlexServer(int plexServerId, CancellationToken cancellationToken)
    {
        _telemetry.ServerInspectionStarted(plexServerId);

        var result = await Result.Try(
            async Task<Result> () =>
            {
                // Check all Plex Server Connections
                var checkResult = await _commandExecutor.Send(
                    new CheckAllConnectionsStatusByPlexServerCommand(plexServerId, Timeout: 5),
                    cancellationToken
                );

                if (checkResult.IsCancelledOrFailed)
                    return checkResult.ToResult();

                using var dbContext = await _dbContextFactory.CreateAsync();
                return await RefreshAndSyncLibraries(dbContext, plexServerId, cancellationToken);
            },
            exception =>
            {
                if (exception is OperationCanceledException && !cancellationToken.IsCancellationRequested)
                    return new Error(exception.Message).CausedBy(exception);

                return new ExceptionalError(exception);
            }
        );

        _telemetry.ServerInspectionFinished(plexServerId, result);
        return result;
    }

    private async Task<Result> RefreshAndSyncLibraries(
        IReaparrDbContext dbContext,
        int plexServerId,
        CancellationToken cancellationToken
    )
    {
        // Refresh accessible libraries
        var accountIds = await dbContext
            .PlexAccountServers.WhereHasSyncToken()
            .Where(x => x.PlexServerId == plexServerId && x.PlexServer!.IsEnabled)
            .OrderBy(x => x.PlexAccountId)
            .Select(x => x.PlexAccountId)
            .ToListAsync(cancellationToken);

        var result = Result.Ok();
        foreach (var accountId in accountIds)
        {
            var refreshResult = await _commandExecutor.Send(
                new RefreshLibraryAccessCommand(accountId, plexServerId),
                cancellationToken
            );
            if (refreshResult.IsCancelledOrFailed)
            {
                result.WithErrors(refreshResult.LogIfFailed().Errors);
                if (refreshResult.IsCancelled)
                    return result;
            }
        }

        // Notify front-end after every eligible account has reconciled its library access.
        await _notificationHubService.SendRefreshNotificationAsync([
            RefreshDataType.PlexAccount,
            RefreshDataType.PlexLibrary,
        ]);

        return result;
    }
}
