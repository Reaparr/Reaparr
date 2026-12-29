namespace Reaparr.Application.Contracts;

public record SendNotificationResult(Result Result) : IEvent
{
    public DownloadTaskKey? DownloadTask { get; init; }
    public DownloadStatus? FailureStatus { get; init; }
    public bool IsRetry { get; init; }
}
