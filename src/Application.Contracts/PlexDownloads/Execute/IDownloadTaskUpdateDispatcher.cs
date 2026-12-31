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
    /// Publishes deletions and refreshed rollups for surviving parents in one patch per server.
    /// </summary>
    Task OnTasksDeletedAsync(
        IReadOnlyCollection<DownloadTaskKey> keys,
        IReadOnlyCollection<DownloadTaskKey> survivingParents,
        CancellationToken cancellationToken = default
    );

    long GetLifecycleRevision(Guid nodeId);

    /// <summary>
    /// Applies the transition to the current phase under the progress gate and reports persistence failures.
    /// Use the revision-checked overload when the request belongs to a specific attempt.
    /// </summary>
    Task<(bool Committed, Result Outcome)> TryChangeStatusAsync(
        DownloadTaskKey key,
        DownloadStatus newStatus,
        CancellationToken cancellationToken
    );

    /// <summary>
    /// Changes a file only if both its status and lifecycle revision still match the caller's observation.
    /// A stale request is a successful no-op; a committed write can still fail during follow-up work.
    /// </summary>
    Task<(bool Committed, Result Outcome)> TryChangeStatusAsync(
        DownloadTaskKey key,
        DownloadStatus expectedStatus,
        long expectedRevision,
        DownloadStatus newStatus,
        CancellationToken cancellationToken,
        Result? errorResult = null
    );

    /// <summary>
    /// Records a verified move and reports the committed transition separately from follow-up failures.
    /// </summary>
    Task<(bool Committed, Result Outcome)> OnFileMovedAsync(DownloadTaskKey key, string filePath, long finalBytes);

    /// <summary>
    /// Persists terminal progress for the claimed revision. A failed patch cannot undo a committed write.
    /// </summary>
    Task<(bool Committed, Result Outcome)> PersistProgressAsync(
        DownloadTaskKey key,
        DownloadTaskProgress progress,
        DirectDownloadSnapshot? snapshot = null,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// Buffers the current writer's progress for periodic persistence and patch dispatch.
    /// </summary>
    void OnProgressUpdated(DownloadTaskKey key, DownloadTaskProgress progress, DirectDownloadSnapshot? snapshot = null);

    /// <summary>
    /// Discards offsets only for the observed revision and advances it once on success.
    /// A superseded download returns cancellation and must not start a replacement transfer.
    /// </summary>
    Task<Result> ResetProgressAsync(
        DownloadTaskKey key,
        long expectedRevision,
        long dataTotal,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// Queues a scope entry so the next periodic flush sends a patch with the already-persisted file transfer progress.
    /// </summary>
    void NotifyFileTransferProgress(DownloadTaskKey key);
}
