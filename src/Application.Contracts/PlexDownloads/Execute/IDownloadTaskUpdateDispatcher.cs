namespace Reaparr.Application.Contracts;

public interface IDownloadTaskUpdateDispatcher
{
    /// <summary>
    /// Materializes a detached download tree with the patch sequence watermark captured before reading it.
    /// Clients replay patches newer than the watermark because they may not be reflected in the snapshot.
    /// Servers with no emitted patch have no dictionary entry and therefore imply watermark zero.
    /// </summary>
    Task<DownloadSnapshotDTO> GetSnapshotAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Handles a download status change by persisting status updates and scheduling immediate/periodic patch updates.
    /// </summary>
    Task OnStatusChangedAsync(
        DownloadTaskKey key,
        DownloadStatus newStatus,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// Handles a download status change and appends an optional error log entry.
    /// </summary>
    Task OnStatusChangedAsync(
        DownloadTaskKey key,
        DownloadStatus newStatus,
        Result? errorResult,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// Publishes deletions and refreshed rollups for surviving parents in one patch per server.
    /// </summary>
    Task OnTasksDeletedAsync(
        IReadOnlyCollection<DownloadTaskKey> keys,
        IReadOnlyCollection<DownloadTaskKey> survivingParents,
        CancellationToken cancellationToken = default
    );

    long GetLifecycleRevision(Guid nodeId);

    /// <summary>
    /// Queues a still-paused part unless a newer pause or stop superseded the handoff.
    /// </summary>
    Task<(bool Committed, Result Outcome)> QueuePausedPartAsync(DownloadTaskKey key, long revision);

    /// <summary>
    /// Restores a provisional queue entry, matching the committed revision for a guarded multipart resume.
    /// </summary>
    Task<Result> RestoreQueuedTaskAsync(DownloadTaskKey key, DownloadStatus previousStatus, long? queuedRevision);

    /// <summary>
    /// Records a verified move and reports the committed transition separately from follow-up failures.
    /// </summary>
    Task<(bool Committed, Result Outcome)> OnFileMovedAsync(DownloadTaskKey key, string filePath, long finalBytes);

    /// <summary>
    /// Persists a terminal progress update immediately, bypassing the buffered progress queue.
    /// </summary>
    Task<Result> PersistProgressAsync(
        DownloadTaskKey key,
        DownloadTaskProgress progress,
        DirectDownloadSnapshot? snapshot = null,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// Buffers a progress update for periodic persistence and patch dispatch.
    /// </summary>
    void OnProgressUpdated(DownloadTaskKey key, DownloadTaskProgress progress, DirectDownloadSnapshot? snapshot = null);

    /// <summary>
    /// Discards the previous attempt's offsets and snapshot before accepting fresh progress.
    /// </summary>
    Task<Result> ResetProgressAsync(DownloadTaskKey key, long dataTotal, CancellationToken cancellationToken = default);

    /// <summary>
    /// Queues a scope entry so the next periodic flush sends a patch with the already-persisted file transfer progress.
    /// </summary>
    void NotifyFileTransferProgress(DownloadTaskKey key);
}
