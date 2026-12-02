namespace Reaparr.Application;

public sealed partial class NotificationDispatcher
{
    private static NotificationEvent? GetArrHealthEvent(
        TestConnectionStatus previousStatus,
        int? previousHttpStatusCode,
        TestConnectionResult current,
        (
            NotificationEvent Unreachable,
            NotificationEvent Reachable,
            NotificationEvent Rejected,
            NotificationEvent Restored
        ) events
    )
    {
        if (previousHttpStatusCode.HasValue && IsUnreachable(current.Status, current.HttpStatusCode))
            return events.Unreachable;
        if (IsUnreachable(previousStatus, previousHttpStatusCode) && current.HttpStatusCode.HasValue)
            return events.Reachable;
        if (previousStatus == TestConnectionStatus.Success && current.HttpStatusCode is 401 or 403)
            return events.Rejected;
        if (previousHttpStatusCode is 401 or 403 && current.Status == TestConnectionStatus.Success)
            return events.Restored;

        return null;
    }

    private static bool IsUnreachable(TestConnectionStatus status, int? httpStatusCode) =>
        status == TestConnectionStatus.ConnectionFailed && httpStatusCode is null;
}
