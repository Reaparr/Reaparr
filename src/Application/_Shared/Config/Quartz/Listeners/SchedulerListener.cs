namespace Reaparr.Application;

public sealed class SchedulerListener(ILogger log, IEventPublisher eventPublisher) : ISchedulerListener
{
    private readonly ILogger _log = log.ForContext<SchedulerListener>();

    public string Name => nameof(SchedulerListener);

    public ValueTask SchedulerError(
        IScheduler scheduler,
        SchedulerErrorContext errorContext,
        CancellationToken cancellationToken = default
    )
    {
        // Quartz supplies no operation field. Only use its known labels, never arbitrary exception or job data.
        var operation = errorContext.Message switch
        {
            "An error occurred while scanning for the next trigger to fire." => "AcquireNextTriggersAndFireDue",
            var message
                when message.StartsWith("An error occurred while firing triggers '", StringComparison.Ordinal) =>
                "FireTriggers",
            _ => "SchedulerError",
        };
        var cause = errorContext.Exception.GetBaseException();
        var sqlite = cause as Microsoft.Data.Sqlite.SqliteException;
        _log.Here()
            .Error(
                "Quartz {SchedulerName} {Operation} failed ({ErrorType}, {CauseType}, SQLite {SqliteErrorCode}/{SqliteExtendedErrorCode}) for job {JobKey}, trigger {TriggerKey}, firing {FireInstanceId}",
                scheduler.SchedulerName,
                operation,
                errorContext.Exception.GetType().Name,
                cause.GetType().Name,
                sqlite?.SqliteErrorCode,
                sqlite?.SqliteExtendedErrorCode,
                errorContext.JobKey?.ToString(),
                errorContext.TriggerKey?.ToString(),
                errorContext.FireInstanceId
            );

        if (operation != "AcquireNextTriggersAndFireDue")
            return ValueTask.CompletedTask;

        var result = Result.Fail(
            "Quartz failed to acquire triggers. Queued downloads may stall. Check the scheduler logs and database availability."
        );
        return new ValueTask(eventPublisher.PublishAsync(new SendNotificationResult(result), cancellationToken));
    }
}
