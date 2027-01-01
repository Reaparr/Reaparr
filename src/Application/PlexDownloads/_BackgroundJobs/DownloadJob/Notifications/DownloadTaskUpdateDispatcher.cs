using System.Collections.Concurrent;
using System.Threading.Channels;
using ByteSizeLib;
using Microsoft.Extensions.Hosting;

namespace Reaparr.Application;

/// <summary>
/// Coordinates download task update ingestion and dispatches optimized patch updates to the front-end.
/// Status changes are immediate; progress is coalesced on a one-second cadence.
/// </summary>
public class DownloadTaskUpdateDispatcher : BackgroundService, IDownloadTaskUpdateDispatcher
{
    private readonly ILogger _log;
    private readonly IReaparrDbContextFactory _dbContextFactory;
    private readonly IDownloadHubService _downloadHubService;
    private readonly IServerDownloadCalendar _calendar;
    private readonly IDownloadTaskScheduler _downloadTaskScheduler;
    private readonly INotificationIntegration _notifications;
    private readonly ITelemetry _telemetry;
    private readonly Channel<ImmediatePatchRequest> _statusChannel;
    private readonly ConcurrentDictionary<Guid, BufferedProgressUpdate> _progressByNodeId;
    private readonly ConcurrentDictionary<int, long> _sequenceByServer;
    private readonly SemaphoreSlim _publicationGate;
    private readonly SemaphoreSlim[] _progressGates;
    private readonly ConcurrentDictionary<Guid, byte> _finalizedProgressNodes;
    private readonly ConcurrentDictionary<Guid, ProgressScopeKey> _scopeByNodeId;
    private readonly ConcurrentDictionary<Guid, DownloadStatus> _statusByNodeId;
    private readonly ConcurrentDictionary<Guid, DownloadTaskProgress> _lastProgressLogByNodeId;
    private readonly ConcurrentDictionary<Guid, long> _lifecycleRevisionByNodeId;
    private const long PROGRESS_LOG_DATA_THRESHOLD_BYTES = 1024 * 1024;
    private const decimal PROGRESS_LOG_PERCENTAGE_THRESHOLD = 1m;
    private int _retirementPending;

    private void AdvanceLifecycleRevision(Guid nodeId) =>
        _lifecycleRevisionByNodeId.AddOrUpdate(nodeId, 1, (_, revision) => revision + 1);

    /// <summary>
    /// Creates a new dispatcher instance.
    /// </summary>
    public DownloadTaskUpdateDispatcher(
        ILogger log,
        IReaparrDbContextFactory dbContextFactory,
        IDownloadHubService downloadHubService,
        IServerDownloadCalendar calendar,
        IDownloadTaskScheduler downloadTaskScheduler,
        ITelemetry telemetry,
        INotificationIntegration notifications
    )
    {
        _log = log.ForContext<DownloadTaskUpdateDispatcher>();
        _dbContextFactory = dbContextFactory;
        _downloadHubService = downloadHubService;
        _calendar = calendar;
        _downloadTaskScheduler = downloadTaskScheduler;
        _telemetry = telemetry;
        _notifications = notifications;
        _statusChannel = Channel.CreateUnbounded<ImmediatePatchRequest>(
            new UnboundedChannelOptions { SingleReader = true, SingleWriter = false }
        );
        _progressByNodeId = new ConcurrentDictionary<Guid, BufferedProgressUpdate>();
        // Fixed stripes stay alive while queued users finish, without retaining a gate per historical download.
        _progressGates = Enumerable.Range(0, 64).Select(_ => new SemaphoreSlim(1, 1)).ToArray();
        _finalizedProgressNodes = new ConcurrentDictionary<Guid, byte>();
        _sequenceByServer = new ConcurrentDictionary<int, long>();
        _publicationGate = new SemaphoreSlim(1, 1);
        _scopeByNodeId = new ConcurrentDictionary<Guid, ProgressScopeKey>();
        _statusByNodeId = new ConcurrentDictionary<Guid, DownloadStatus>();
        _lastProgressLogByNodeId = new ConcurrentDictionary<Guid, DownloadTaskProgress>();
        _lifecycleRevisionByNodeId = new ConcurrentDictionary<Guid, long>();
    }

    /// <inheritdoc />
    public async Task<DownloadSnapshotDTO> GetSnapshotAsync(CancellationToken cancellationToken = default)
    {
        // A patch reserves its sequence before reading its roots. A later snapshot will therefore
        // supersede even a pre-clear patch still waiting for another server's hub send.
        var watermark = _sequenceByServer.ToDictionary(x => x.Key, x => x.Value);
        using var dbContext = await _dbContextFactory.CreateAsync();
        var downloads = await dbContext.GetDownloadSnapshotByServerAsync(cancellationToken: cancellationToken);

        return new DownloadSnapshotDTO { Downloads = downloads, PatchSequenceByServer = watermark };
    }

    private Task<bool> NotifyFileStatusAsync(
        DownloadTaskKey key,
        DownloadStatus previous,
        DownloadStatus status,
        MovedDownloadFile? output
    ) =>
        (previous, status) switch
        {
            (DownloadStatus.Queued, DownloadStatus.Downloading) => _notifications.TrackDownloadStartedAsync(
                key.Id,
                key.Type
            ),
            (DownloadStatus.AutoPaused, DownloadStatus.Downloading) => _notifications.TrackDownloadResumedAsync(
                key.Id,
                key.Type,
                status
            ),
            (DownloadStatus.Downloading, DownloadStatus.AutoPaused)
            or (DownloadStatus.Moving, DownloadStatus.AutoMovePaused) => _notifications.TrackDownloadPausedAsync(
                key.Id,
                key.Type,
                status
            ),
            (
                _,
                DownloadStatus.AuthError
                    or DownloadStatus.PlexPassRequired
                    or DownloadStatus.SourceUnavailable
                    or DownloadStatus.IntegrityError
            ) => _notifications.TrackDownloadFailedAsync(key.Id, key.Type, status),
            (DownloadStatus.MoveFinished, DownloadStatus.Completed) when output is { } moved =>
                _notifications.TrackDownloadCompletedAsync(
                    key.Id,
                    key.Type,
                    null,
                    Path.GetFileName(moved.FilePath),
                    moved.FilePath,
                    moved.FinalBytes
                ),
            _ => Task.FromResult(false),
        };

    /// <inheritdoc />
    public async Task OnStatusChangedAsync(
        DownloadTaskKey key,
        DownloadStatus newStatus,
        CancellationToken cancellationToken = default
    )
    {
        var (_, outcome) = await ApplyStatusAsync(key, newStatus, null, cancellationToken);
        outcome.LogIfFailed();
    }

    /// <inheritdoc />
    public async Task OnTasksDeletedAsync(
        IReadOnlyCollection<DownloadTaskKey> keys,
        IReadOnlyCollection<DownloadTaskKey> survivingParents,
        CancellationToken cancellationToken = default
    )
    {
        if (keys.Count == 0)
            return;

        var outcome = await Result.Try(async Task () =>
        {
            var retirement = await Result.Try(RetireDeletedNodesAsync);
            if (retirement.IsFailed)
            {
                Interlocked.Exchange(ref _retirementPending, 1);
                retirement.LogError();
            }

            await PublishDeletionPatchesAsync(keys, survivingParents, cancellationToken);
        });
        outcome.LogIfFailed();
    }

    public long GetLifecycleRevision(Guid nodeId) => _lifecycleRevisionByNodeId.GetValueOrDefault(nodeId);

    public Task<(bool Committed, Result Outcome)> TryChangeStatusAsync(
        DownloadTaskKey key,
        DownloadStatus newStatus,
        CancellationToken cancellationToken
    ) => ApplyStatusAsync(key, newStatus, null, cancellationToken);

    public Task<(bool Committed, Result Outcome)> TryChangeStatusAsync(
        DownloadTaskKey key,
        DownloadStatus expectedStatus,
        long expectedRevision,
        DownloadStatus newStatus,
        CancellationToken cancellationToken,
        Result? errorResult = null
    ) =>
        ApplyStatusAsync(
            key,
            newStatus,
            errorResult,
            cancellationToken,
            expectedRevision: expectedRevision,
            expectedStatus: expectedStatus
        );

    public Task<(bool Committed, Result Outcome)> OnFileMovedAsync(
        DownloadTaskKey key,
        string filePath,
        long finalBytes
    ) =>
        ApplyStatusAsync(
            key,
            DownloadStatus.Completed,
            null,
            CancellationToken.None,
            new MovedDownloadFile(filePath, finalBytes)
        );

    private async Task<(bool Committed, Result Outcome)> ApplyStatusAsync(
        DownloadTaskKey key,
        DownloadStatus newStatus,
        Result? errorResult,
        CancellationToken cancellationToken,
        MovedDownloadFile? output = null,
        long? expectedRevision = null,
        DownloadStatus? expectedStatus = null
    )
    {
        var committed = false;
        var outcome = await Result.Try(async Task<Result> () =>
        {
            if (newStatus is DownloadStatus.Deleted)
            {
                var retirement = await Result.Try(RetireDeletedNodesAsync);
                if (retirement.IsFailed)
                {
                    Interlocked.Exchange(ref _retirementPending, 1);
                    retirement.LogError();
                }
                await PublishDeletionPatchesAsync([key], [], cancellationToken);
                return Result.Ok();
            }

            var statusGate = GetProgressGate(key.Id);
            await statusGate.WaitAsync(cancellationToken);
            try
            {
                using var dbContext = await _dbContextFactory.CreateAsync();
                var currentStatus = await dbContext.GetDownloadStatusAsync(key);
                if (currentStatus is null)
                {
                    RetireNode(key.Id);
                    return Result.Ok();
                }

                if (newStatus is DownloadStatus.MoveFinished or DownloadStatus.MoveError or DownloadStatus.Moving)
                {
                    if (
                        currentStatus.Value.ToDownloadTaskPhase() != DownloadTaskPhase.FileTransfer
                        || (
                            currentStatus == DownloadStatus.MoveFinished
                            && newStatus is DownloadStatus.MoveError or DownloadStatus.Moving
                        )
                    )
                        return Result.Ok();
                    expectedStatus ??= currentStatus;
                }

                var pausing =
                    newStatus
                    is DownloadStatus.Paused
                        or DownloadStatus.AutoPaused
                        or DownloadStatus.MovePaused
                        or DownloadStatus.AutoMovePaused;
                if (pausing && currentStatus is DownloadStatus.MoveFinished or DownloadStatus.Completed)
                    return Result.Ok();
                // A stale Quartz key must not turn a manual hold, unfinished refresh or failure into automatic work.
                if (
                    newStatus is DownloadStatus.AutoPaused or DownloadStatus.AutoMovePaused
                    && currentStatus
                        is not (
                            DownloadStatus.Queued
                            or DownloadStatus.Downloading
                            or DownloadStatus.AutoPaused
                            or DownloadStatus.DownloadFinished
                            or DownloadStatus.Moving
                            or DownloadStatus.AutoMovePaused
                        )
                )
                    return Result.Ok();
                if (pausing)
                {
                    var movePause = newStatus is DownloadStatus.MovePaused or DownloadStatus.AutoMovePaused;
                    if (movePause != (currentStatus.Value.ToDownloadTaskPhase() == DownloadTaskPhase.FileTransfer))
                        return Result.Ok();
                }

                expectedStatus ??=
                    output is not null ? DownloadStatus.MoveFinished
                    : pausing ? currentStatus
                    : null;
                if (expectedStatus is not null && currentStatus != expectedStatus)
                    return Result.Ok();
                if (expectedRevision is { } revision && GetLifecycleRevision(key.Id) != revision)
                    return Result.Ok();

                var hasStatusChanged = currentStatus != newStatus;
                // A failed attempt or queue rollback can leave a partial for the next writer.
                var interruptedDownload =
                    currentStatus == DownloadStatus.Downloading && DownloadJob.CanStartDownload(newStatus);
                _statusByNodeId[key.Id] = newStatus;

                if (hasStatusChanged)
                {
                    try
                    {
                        if (
                            interruptedDownload
                            || newStatus
                                is DownloadStatus.Paused
                                    or DownloadStatus.AutoPaused
                                    or DownloadStatus.DownloadFinished
                        )
                            await PersistBufferedProgressAsync(dbContext, key, cancellationToken);

                        if (await dbContext.SetDownloadStatus(key, newStatus, expectedStatus) != 1)
                        {
                            var persistedStatus = await dbContext.GetDownloadStatusAsync(key);
                            if (persistedStatus is { } status)
                                _statusByNodeId[key.Id] = status;
                            else
                                RetireNode(key.Id);

                            return Result.Ok();
                        }
                        committed = true;
                    }
                    catch
                    {
                        _statusByNodeId[key.Id] = currentStatus.Value;
                        throw;
                    }
                    // Another request can observe the persisted status while notification delivery is pending.
                    AdvanceLifecycleRevision(key.Id);
                }

                if (
                    newStatus == DownloadStatus.MoveError
                    || hasStatusChanged
                        && (
                            pausing
                            || interruptedDownload
                            || currentStatus is DownloadStatus.Downloading or DownloadStatus.Moving
                        )
                )
                    await dbContext.ClearDownloadSpeed(key, CancellationToken.None);

                if (hasStatusChanged)
                {
                    if (key.Type.IsDownloadable())
                    {
                        try
                        {
                            await NotifyFileStatusAsync(key, currentStatus.Value, newStatus, output);
                        }
                        catch (Exception ex)
                        {
                            // External delivery must not interrupt status logs, parent rollups, or the UI patch.
                            _log.Here()
                                .Warning(
                                    "Download notification failed for {TaskId} ({Status}): {ErrorType}",
                                    key.Id,
                                    newStatus,
                                    ex.GetType().Name
                                );
                        }
                    }
                    // A committed status must reach its ancestors even if the caller goes away.
                    await LogStatusChangeAsync(dbContext, key, newStatus, CancellationToken.None);
                    ResetProgressJourneyTrackingIfNeeded(key.Id, newStatus);
                }
                else
                {
                    // A repeated pause or a stop that already reset progress supersedes an in-flight start.
                    if (
                        key.Type.IsDownloadable()
                        && newStatus is DownloadStatus.Paused or DownloadStatus.MovePaused or DownloadStatus.Stopped
                    )
                    {
                        AdvanceLifecycleRevision(key.Id);
                        // Stop already persisted the reset. Its revision is committed even if publication fails.
                        committed = newStatus == DownloadStatus.Stopped;
                    }

                    await dbContext.CreateDownloadClientLog(
                        key,
                        NotificationLevel.Debug,
                        newStatus,
                        $"Status change request ignored because task is already in status: {newStatus}"
                    );
                }

                if (
                    currentStatus == DownloadStatus.Downloading
                    || newStatus == DownloadStatus.Downloading
                        && await _downloadTaskScheduler.IsServerDownloading(key.PlexServerId)
                )
                {
                    var refresh = await _calendar.UpdateScheduledLimitsAsync(cancellationToken: CancellationToken.None);
                    refresh.LogIfFailed();
                }
                var publicationToken = committed ? CancellationToken.None : cancellationToken;
                var changedParentStatuses = await dbContext.DetermineDownloadStatus(key, publicationToken);
                var rootKey = await dbContext.GetRootDownloadTaskKeyAsync(key, cancellationToken: publicationToken);
                if (rootKey is null)
                    return Result.Ok();

                var changedNodeIds = changedParentStatuses.Select(x => x.Key.Id).Append(key.Id).Distinct().ToList();
                if (hasStatusChanged || changedParentStatuses.Count > 0)
                {
                    var rootStatus = changedParentStatuses.FirstOrDefault(x => x.Key == rootKey);
                    if (rootStatus.Key is null && hasStatusChanged && key == rootKey)
                        rootStatus = (rootKey, newStatus);

                    if (rootStatus.Key is not null)
                    {
                        var rootMetadata = await dbContext.GetRootDownloadTaskLifecycleMetadataAsync(
                            rootStatus.Key,
                            CancellationToken.None
                        );
                        if (rootMetadata is not null)
                            _telemetry.DownloadLifecycleChanged(
                                rootStatus.Key,
                                rootStatus.Status,
                                rootMetadata.CreatedAt,
                                (
                                    rootMetadata.SonarrIntegrationId,
                                    rootMetadata.RadarrIntegrationId
                                ).ToIntegrationIdentity(),
                                DateTime.UtcNow
                            );
                    }
                    await _statusChannel.Writer.WriteAsync(
                        new ImmediatePatchRequest(ProgressScopeKey.From(rootKey), changedNodeIds),
                        publicationToken
                    );
                }

                var scope = ProgressScopeKey.From(rootKey);
                _scopeByNodeId[key.Id] = scope;
                _progressByNodeId.AddOrUpdate(
                    key.Id,
                    _ => BufferedProgressUpdate.FromStatus(key),
                    (_, current) =>
                        newStatus is DownloadStatus.Downloading or DownloadStatus.Queued
                        && current.Progress?.LifecycleRevision == GetLifecycleRevision(key.Id)
                            ? current with
                            {
                                NodeId = key.Id,
                                Key = key,
                            }
                            : BufferedProgressUpdate.FromStatus(key)
                );

                if (errorResult is not null)
                {
                    await dbContext.CreateDownloadClientLog(
                        key,
                        NotificationLevel.Error,
                        newStatus,
                        errorResult.ToString()
                    );
                }

                return Result.Ok();
            }
            finally
            {
                statusGate.Release();
            }
        });
        return (committed, outcome);
    }

    /// <inheritdoc />
    public async Task<(bool Committed, Result Outcome)> PersistProgressAsync(
        DownloadTaskKey key,
        DownloadTaskProgress progress,
        DirectDownloadSnapshot? snapshot = null,
        CancellationToken cancellationToken = default
    )
    {
        var progressGate = GetProgressGate(key.Id);
        await progressGate.WaitAsync(cancellationToken);
        try
        {
            if (GetLifecycleRevision(key.Id) != progress.LifecycleRevision)
                return (false, Result.Ok());

            var committed = false;
            var outcome = await Result.Try(async Task<Result> () =>
            {
                using var dbContext = await _dbContextFactory.CreateAsync();
                if (await dbContext.UpdateDownloadProgress(key, progress, snapshot, cancellationToken) == 0)
                {
                    if (await dbContext.GetDownloadStatusAsync(key) is null)
                        RetireNode(key.Id);
                    return Result.Ok();
                }

                // A failed write must leave the estimate available to pause or failure settlement.
                committed = true;
                _finalizedProgressNodes[key.Id] = 0;
                _progressByNodeId.TryRemove(key.Id, out _);
                var scope = await ResolveScopeAsync(dbContext, key, cancellationToken);
                if (scope is null)
                    return Result.Ok();

                return await SendPatchAsync(scope, [key.Id], cancellationToken, dbContext);
            });
            return (committed, outcome);
        }
        finally
        {
            progressGate.Release();
        }
    }

    /// <inheritdoc />
    public async Task<Result> ResetProgressAsync(
        DownloadTaskKey key,
        long expectedRevision,
        long dataTotal,
        CancellationToken cancellationToken = default
    )
    {
        var progressGate = GetProgressGate(key.Id);
        await progressGate.WaitAsync(cancellationToken);
        try
        {
            // A pause followed by a requeue makes the row writable again, but not by the old worker.
            if (GetLifecycleRevision(key.Id) != expectedRevision)
                return Result.Fail(new DownloadSupersededError()).LogIfFailed();

            return await Result.Try(async Task<Result> () =>
            {
                using var dbContext = await _dbContextFactory.CreateAsync();
                var updated = await dbContext.UpdateDownloadProgress(
                    key,
                    new DownloadTaskProgress { DataTotal = dataTotal },
                    snapshot: null,
                    cancellationToken
                );
                if (updated == 0)
                {
                    if (await dbContext.GetDownloadStatusAsync(key) is not null)
                        return Result.Fail(new DownloadSupersededError()).LogIfFailed();

                    RetireNode(key.Id);
                    return ResultExtensions.EntityNotFound(nameof(DownloadTaskFileBase), key.Id).LogIfFailed();
                }

                // A flush that captured the old entry must claim it again under this same gate.
                _progressByNodeId.TryRemove(key.Id, out _);
                AdvanceLifecycleRevision(key.Id);
                _finalizedProgressNodes.TryRemove(key.Id, out _);
                _lastProgressLogByNodeId.TryRemove(key.Id, out _);
                _progressByNodeId.TryAdd(key.Id, BufferedProgressUpdate.FromStatus(key));
                return Result.Ok();
            });
        }
        finally
        {
            progressGate.Release();
        }
    }

    /// <inheritdoc />
    public void OnProgressUpdated(
        DownloadTaskKey key,
        DownloadTaskProgress progress,
        DirectDownloadSnapshot? snapshot = null
    )
    {
        if (
            !IsCurrentProgress(key.Id, progress)
            || _statusByNodeId.TryGetValue(key.Id, out var status)
                && status is not (DownloadStatus.Queued or DownloadStatus.Downloading)
        )
            return;

        var update = new BufferedProgressUpdate
        {
            NodeId = key.Id,
            Key = key,
            Progress = progress,
            Snapshot = snapshot,
        };

        // The attempt can change between admission and replacing an existing tick.
        _progressByNodeId.AddOrUpdate(key.Id, update, (id, current) =>
            IsCurrentProgress(id, progress) ? update : current
        );
    }

    private bool IsCurrentProgress(Guid id, DownloadTaskProgress progress) =>
        GetLifecycleRevision(id) == progress.LifecycleRevision && !_finalizedProgressNodes.ContainsKey(id);

    /// <inheritdoc />
    public void NotifyFileTransferProgress(DownloadTaskKey key)
    {
        _progressByNodeId.AddOrUpdate(
            key.Id,
            _ => BufferedProgressUpdate.FromStatus(key),
            (_, current) => current with { NodeId = key.Id, Key = key }
        );
    }

    /// <summary>
    /// Runs the background processing loop for immediate status patches and periodic progress flushes.
    /// </summary>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var immediateStatusTask = ProcessStatusQueueAsync(stoppingToken);
        var periodicTimer = new PeriodicTimer(TimeSpan.FromSeconds(1));

        var result = await Result.Try(async Task () =>
        {
            while (await periodicTimer.WaitForNextTickAsync(stoppingToken))
            {
                if (Interlocked.Exchange(ref _retirementPending, 0) != 0)
                {
                    var retirement = await Result.Try(RetireDeletedNodesAsync);
                    if (retirement.IsFailed)
                    {
                        Interlocked.Exchange(ref _retirementPending, 1);
                        retirement.LogError();
                    }
                }
                await FlushProgressAsync(stoppingToken);
            }
        });

        if (!result.IsCancelled && result.IsFailed)
            result.LogError();

        periodicTimer.Dispose();
        _statusChannel.Writer.TryComplete();
        await immediateStatusTask;
    }

    /// <summary>
    /// Reads immediate status patch requests from the channel and dispatches them to clients.
    /// </summary>
    private async Task ProcessStatusQueueAsync(CancellationToken stoppingToken)
    {
        var result = await Result.Try(async Task () =>
        {
            await foreach (var request in _statusChannel.Reader.ReadAllAsync(stoppingToken))
            {
                var changedByScope = new Dictionary<ProgressScopeKey, HashSet<Guid>>();
                MergeImmediatePatchRequest(changedByScope, request);

                while (_statusChannel.Reader.TryRead(out var queuedRequest))
                    MergeImmediatePatchRequest(changedByScope, queuedRequest);

                foreach (var pair in changedByScope)
                {
                    var sendResult = await SendPatchAsync(pair.Key, pair.Value.ToList(), stoppingToken);
                    if (sendResult.IsFailed)
                        sendResult.LogError();
                }
            }
        });

        if (result.IsCancelled && !stoppingToken.IsCancellationRequested)
            result.LogWarning();
        else if (result.IsFailed && !result.IsCancelled)
            result.LogError();
    }

    private static void MergeImmediatePatchRequest(
        Dictionary<ProgressScopeKey, HashSet<Guid>> changedByScope,
        ImmediatePatchRequest patchRequest
    )
    {
        if (!changedByScope.TryGetValue(patchRequest.Scope, out var changedIds))
        {
            changedIds = [];
            changedByScope[patchRequest.Scope] = changedIds;
        }

        foreach (var changedId in patchRequest.ChangedNodeIds)
            changedIds.Add(changedId);
    }

    /// <summary>
    /// Flushes buffered progress updates, persists the latest values, and emits changed-node + ancestor patches.
    /// </summary>
    private async Task FlushProgressAsync(CancellationToken cancellationToken)
    {
        var nodeSnapshot = _progressByNodeId.Values;
        if (nodeSnapshot.Count == 0)
            return;

        var changedNodeIdsByScope = new Dictionary<ProgressScopeKey, HashSet<Guid>>();
        var persistedUpdates = new List<BufferedProgressUpdate>(nodeSnapshot.Count);
        using var dbContext = await _dbContextFactory.CreateAsync();
        foreach (var bufferedProgress in nodeSnapshot)
        {
            var flushResult = await TryFlushBufferedProgressAsync(
                dbContext,
                bufferedProgress,
                changedNodeIdsByScope,
                persistedUpdates,
                cancellationToken
            );

            if (flushResult.IsFailed)
            {
                _log.Here()
                    .Error(
                        "Failed to flush buffered progress for {DownloadTaskKey}. Requeuing latest value",
                        bufferedProgress.Key
                    );
                flushResult.LogError();
            }
        }

        if (changedNodeIdsByScope.Count == 0)
            return;

        var sendResult = await SendPatchesAsync(dbContext, changedNodeIdsByScope, cancellationToken);
        if (sendResult.IsFailed)
        {
            sendResult.LogIfFailed();
            foreach (var update in persistedUpdates)
                _progressByNodeId.TryAdd(update.NodeId, BufferedProgressUpdate.FromStatus(update.Key));
        }

        // Journey logging must not delay the patches for this batch.
        foreach (var update in persistedUpdates)
        {
            if (update.Progress is not { } progress)
                continue;
            var gate = GetProgressGate(update.Key.Id);
            await gate.WaitAsync(cancellationToken);
            try
            {
                if (!IsCurrentProgress(update.Key.Id, progress))
                    continue;
                var result = await Result.Try(async Task () =>
                {
                    // Log tables generate IDs independently, so log inserts cannot share a tracker.
                    using var logContext = await _dbContextFactory.CreateAsync();
                    if (
                        await logContext.GetDownloadStatusAsync(update.Key) == DownloadStatus.Downloading
                        && ShouldPersistProgressDebug(update.Key.Id, progress)
                    )
                        await WriteProgressJourneyLogAsync(logContext, update.Key, progress, cancellationToken);
                });
                result.LogIfFailed();
            }
            finally
            {
                gate.Release();
            }
        }
    }

    private async Task<Result> TryFlushBufferedProgressAsync(
        IReaparrDbContext dbContext,
        BufferedProgressUpdate bufferedProgress,
        Dictionary<ProgressScopeKey, HashSet<Guid>> changedNodeIdsByScope,
        List<BufferedProgressUpdate> persistedUpdates,
        CancellationToken cancellationToken
    )
    {
        var progressGate = GetProgressGate(bufferedProgress.NodeId);
        await progressGate.WaitAsync(cancellationToken);
        try
        {
            BufferedProgressUpdate? claimedProgress = null;
            var result = await Result.Try(async Task () =>
            {
                if (!_progressByNodeId.TryRemove(bufferedProgress.NodeId, out var latestBufferedProgress))
                    return;
                claimedProgress = latestBufferedProgress;
                bufferedProgress = latestBufferedProgress;
                if (bufferedProgress.Progress is { } progress)
                {
                    if (!IsCurrentProgress(bufferedProgress.NodeId, progress))
                        return;
                    if (
                        await dbContext.UpdateDownloadProgress(
                            bufferedProgress.Key,
                            progress,
                            bufferedProgress.Snapshot,
                            cancellationToken
                        ) == 0
                    )
                    {
                        if (await dbContext.GetDownloadStatusAsync(bufferedProgress.Key) is null)
                            RetireNode(bufferedProgress.NodeId);
                        return;
                    }
                }
                else if (await dbContext.GetDownloadStatusAsync(bufferedProgress.Key) is null)
                {
                    RetireNode(bufferedProgress.NodeId);
                    return;
                }

                var scope = await ResolveScopeAsync(dbContext, bufferedProgress.Key, cancellationToken);
                if (scope is null)
                    return;

                if (!changedNodeIdsByScope.TryGetValue(scope, out var changedNodeIds))
                {
                    changedNodeIds = [];
                    changedNodeIdsByScope[scope] = changedNodeIds;
                }

                changedNodeIds.Add(bufferedProgress.NodeId);

                persistedUpdates.Add(bufferedProgress);
            });
            if (result.IsFailed && claimedProgress is not null)
            {
                _progressByNodeId.AddOrUpdate(claimedProgress.NodeId, _ => claimedProgress, (_, current) => current);
            }
            return result;
        }
        finally
        {
            progressGate.Release();
        }
    }

    private SemaphoreSlim GetProgressGate(Guid nodeId) =>
        _progressGates[(int)((uint)nodeId.GetHashCode() % (uint)_progressGates.Length)];

    private async Task RetireDeletedNodesAsync()
    {
        var candidates = _scopeByNodeId
            .Keys.Concat(_statusByNodeId.Keys)
            .Concat(_finalizedProgressNodes.Keys)
            .Concat(_lastProgressLogByNodeId.Keys)
            .Concat(_progressByNodeId.Keys)
            .Distinct()
            .ToArray();
        if (candidates.Length == 0)
            return;
        using var dbContext = await _dbContextFactory.CreateAsync();
        var existingIds = new HashSet<Guid>();
        foreach (var batch in candidates.Chunk(500))
            existingIds.UnionWith(
                (await dbContext.GetDownloadTaskKeysAsync(batch, CancellationToken.None)).Select(existing =>
                    existing.Id
                )
            );
        foreach (var nodeId in candidates.Where(id => !existingIds.Contains(id)))
        {
            var gate = GetProgressGate(nodeId);
            await gate.WaitAsync(CancellationToken.None);
            try
            {
                RetireNode(nodeId);
            }
            finally
            {
                gate.Release();
            }
        }
    }

    private void RetireNode(Guid nodeId)
    {
        _progressByNodeId.TryRemove(nodeId, out _);
        _scopeByNodeId.TryRemove(nodeId, out _);
        _statusByNodeId.TryRemove(nodeId, out _);
        _finalizedProgressNodes.TryRemove(nodeId, out _);
        _lastProgressLogByNodeId.TryRemove(nodeId, out _);
        _lifecycleRevisionByNodeId.TryRemove(nodeId, out _);
    }

    private async Task PublishDeletionPatchesAsync(
        IReadOnlyCollection<DownloadTaskKey> keys,
        IReadOnlyCollection<DownloadTaskKey> survivingParents,
        CancellationToken cancellationToken
    )
    {
        var deletedIdsByServer = keys.GroupBy(k => k.PlexServerId)
            .Select(g => (ServerId: g.Key, DeletedIds: g.Select(k => k.Id).Distinct().ToArray()))
            .Where(x => x.DeletedIds.Length > 0)
            .ToArray();

        if (deletedIdsByServer.Length == 0)
            return;

        // Deletion shares the publication gate with upserts to preserve delivery order.
        await _publicationGate.WaitAsync(cancellationToken);
        try
        {
            foreach (var (serverId, deletedIds) in deletedIdsByServer)
            {
                var sequence = _sequenceByServer.AddOrUpdate(serverId, 1, (_, current) => current + 1);
                // Parent rollups are best-effort: a committed deletion has no later progress tick to retry it.
                List<DownloadPatchDTO> upserts = [];
                if (survivingParents.Any(x => x.PlexServerId == serverId))
                {
                    var load = await Result.Try(async Task () =>
                    {
                        using var db = await _dbContextFactory.CreateAsync();
                        var changes = new Dictionary<ProgressScopeKey, HashSet<Guid>>();
                        foreach (var parent in survivingParents.Where(x => x.PlexServerId == serverId))
                        {
                            var scope = await ResolveScopeAsync(db, parent, cancellationToken);
                            if (scope is null)
                                continue;
                            if (!changes.TryGetValue(scope, out var ids))
                                changes.Add(scope, ids = []);
                            ids.Add(parent.Id);
                        }
                        var patches = await BuildUpsertsAsync(db, changes, cancellationToken);
                        if (patches.TryGetValue(serverId, out var rows))
                            upserts = rows;
                    });
                    load.LogIfFailed();
                    if (cancellationToken.IsCancellationRequested)
                        return;
                }
                var send = await Result.Try(() =>
                    _downloadHubService.SendDownloadPatchAsync(
                        serverId,
                        sequence,
                        upserts,
                        deletedIds,
                        cancellationToken
                    )
                );
                send.LogIfFailed();
                if (cancellationToken.IsCancellationRequested)
                    return;
            }
        }
        finally
        {
            _publicationGate.Release();
        }
    }

    /// <summary>
    /// Builds and sends a status patch containing changed nodes and impacted ancestors.
    /// </summary>
    private async Task<Result> SendPatchAsync(
        ProgressScopeKey scope,
        IReadOnlyCollection<Guid> changedNodeIds,
        CancellationToken cancellationToken,
        IReaparrDbContext? dbContext = null
    )
    {
        if (changedNodeIds.Count == 0)
            return Result.Ok();

        if (dbContext is not null)
            return await SendPatchWithContextAsync(dbContext, scope, changedNodeIds, cancellationToken);

        using var ownedContext = await _dbContextFactory.CreateAsync();
        return await SendPatchWithContextAsync(ownedContext, scope, changedNodeIds, cancellationToken);
    }

    private Task<Result> SendPatchWithContextAsync(
        IReaparrDbContext dbContext,
        ProgressScopeKey scope,
        IReadOnlyCollection<Guid> changedNodeIds,
        CancellationToken cancellationToken
    ) => SendPatchesAsync(dbContext, new() { [scope] = [.. changedNodeIds] }, cancellationToken);

    private static async Task<Dictionary<int, List<DownloadPatchDTO>>> BuildUpsertsAsync(
        IReaparrDbContext dbContext,
        Dictionary<ProgressScopeKey, HashSet<Guid>> changedNodeIdsByScope,
        CancellationToken cancellationToken
    )
    {
        var roots = await GetDownloadProgressRootTasksAsync(
            dbContext,
            changedNodeIdsByScope.Keys.Select(scope => scope.RootKey).ToArray(),
            cancellationToken
        );
        var upsertsByServer = new Dictionary<int, List<DownloadPatchDTO>>();
        foreach (var root in roots)
        {
            var changedNodeIds = changedNodeIdsByScope[ProgressScopeKey.From(root.ToKey())];
            var allNodes = Flatten([root]).ToDictionary(node => node.Id);
            var patchNodeIds = ResolvePatchNodeIds(changedNodeIds, allNodes);
            if (patchNodeIds.Count == 0)
                continue;

            if (!upsertsByServer.TryGetValue(root.PlexServerId, out var upserts))
                upsertsByServer.Add(root.PlexServerId, upserts = []);

            foreach (var id in patchNodeIds)
            {
                var node = allNodes[id];
                upserts.Add(
                    new DownloadPatchDTO
                    {
                        Id = node.Id,
                        ParentId = node.ParentId,
                        Status = node.DownloadStatus,
                        Percentage = node.Percentage,
                        DataReceived = node.DataReceived,
                        DataTotal = node.DataTotal,
                        DownloadSpeed = node.Speed,
                        TimeRemaining = node.TimeRemaining,
                    }
                );
            }
        }
        return upsertsByServer;
    }

    private async Task<Result> SendPatchesAsync(
        IReaparrDbContext dbContext,
        Dictionary<ProgressScopeKey, HashSet<Guid>> changedNodeIdsByScope,
        CancellationToken cancellationToken
    )
    {
        await _publicationGate.WaitAsync(cancellationToken);
        try
        {
            // The per-node gate, when present, is acquired by the caller before this
            // publication gate. This method only reads/maps the current root and awaits
            // its hub send; status/progress database writes remain outside this global
            // publication gate so unrelated mutations do not serialize behind clients.
            var result = await Result.Try(async Task () =>
            {
                // Reserve the entire batch before materialization, not one server at a time during delivery.
                foreach (var serverId in changedNodeIdsByScope.Keys.Select(scope => scope.PlexServerId).Distinct())
                    _sequenceByServer.AddOrUpdate(serverId, 1, (_, current) => current + 1);

                var upsertsByServer = await BuildUpsertsAsync(dbContext, changedNodeIdsByScope, cancellationToken);

                foreach (var (serverId, upserts) in upsertsByServer)
                {
                    await _downloadHubService.SendDownloadPatchAsync(
                        serverId,
                        _sequenceByServer[serverId],
                        upserts,
                        deletedIds: null,
                        cancellationToken
                    );
                }
            });

            return result;
        }
        finally
        {
            _publicationGate.Release();
        }
    }

    /// <summary>
    /// Resolves changed nodes and all ancestor nodes that must be updated in the client tree.
    /// </summary>
    private static IReadOnlyCollection<Guid> ResolvePatchNodeIds(
        IReadOnlyCollection<Guid> changedNodeIds,
        IReadOnlyDictionary<Guid, DownloadTaskGeneric> allNodes
    )
    {
        var patchNodeIds = new HashSet<Guid>();

        foreach (var changedNodeId in changedNodeIds)
        {
            if (!allNodes.TryGetValue(changedNodeId, out var node))
                continue;

            patchNodeIds.Add(node.Id);

            var parentId = node.ParentId;
            while (parentId != Guid.Empty && allNodes.TryGetValue(parentId, out var parentNode))
            {
                patchNodeIds.Add(parentNode.Id);
                parentId = parentNode.ParentId;
            }
        }

        return patchNodeIds;
    }

    /// <summary>
    /// Flattens a hierarchical download task collection into a depth-first sequence.
    /// </summary>
    private static IEnumerable<DownloadTaskGeneric> Flatten(IEnumerable<DownloadTaskGeneric> tasks)
    {
        foreach (var task in tasks)
        {
            yield return task;

            if (task.Children.Count == 0)
                continue;

            foreach (var child in Flatten(task.Children))
                yield return child;
        }
    }

    private async Task<ProgressScopeKey?> ResolveScopeAsync(
        IReaparrDbContext dbContext,
        DownloadTaskKey key,
        CancellationToken cancellationToken
    )
    {
        if (_scopeByNodeId.TryGetValue(key.Id, out var cachedScope))
            return cachedScope;

        var rootKey = await dbContext.GetRootDownloadTaskKeyAsync(key, cancellationToken: cancellationToken);
        if (rootKey is null)
            return null;

        var resolvedScope = ProgressScopeKey.From(rootKey);
        _scopeByNodeId[key.Id] = resolvedScope;
        return resolvedScope;
    }

    private async Task LogStatusChangeAsync(
        IReaparrDbContext dbContext,
        DownloadTaskKey key,
        DownloadStatus status,
        CancellationToken cancellationToken
    )
    {
        var mediaFileName = await GetTaskDisplayNameAsync(dbContext, key, cancellationToken) ?? key.Id.ToString();

        _log.Here()
            .InformationMsg(
                "DownloadTask {DownloadTaskId} ({MediaFileName}) transitioning to {NewStatus}",
                key.Id,
                mediaFileName,
                status
            );

        await dbContext.CreateDownloadClientLog(
            key,
            status.ToNotificationLevel(),
            status,
            $"Download {mediaFileName} transitioned to status: {status}"
        );
    }

    private async Task WriteProgressJourneyLogAsync(
        IReaparrDbContext dbContext,
        DownloadTaskKey key,
        DownloadTaskProgress progress,
        CancellationToken cancellationToken
    )
    {
        var mediaFileName = await GetTaskDisplayNameAsync(dbContext, key, cancellationToken) ?? key.Id.ToString();

        var progressMsg = _log.ForContext("DownloadProgress", true)
            .Here()
            .DebugMsg(
                "[DownloadTaskProgress {MediaFileName} - {Percentage}% - {Speed} - {DataReceived} / {DataTotal} - {TimeRemaining}]",
                mediaFileName,
                progress.Percentage.ToString("F2"),
                DataFormat.FormatSpeedString(progress.DownloadSpeed),
                ByteSize.FromBytes(progress.DataReceived).ToString("MB"),
                ByteSize.FromBytes(progress.DataTotal).ToString("MB"),
                TimeSpan.FromSeconds(progress.TimeRemaining).ToFormattedString()
            );

        await dbContext.CreateDownloadClientLog(key, NotificationLevel.Debug, DownloadStatus.Downloading, progressMsg);
    }

    private bool ShouldPersistProgressDebug(Guid nodeId, DownloadTaskProgress progress)
    {
        if (!_lastProgressLogByNodeId.TryGetValue(nodeId, out var previous))
        {
            _lastProgressLogByNodeId[nodeId] = progress;
            return true;
        }

        var dataDelta = Math.Abs(progress.DataReceived - previous.DataReceived);
        var percentageDelta = Math.Abs(progress.Percentage - previous.Percentage);
        var shouldLog =
            dataDelta >= PROGRESS_LOG_DATA_THRESHOLD_BYTES || percentageDelta >= PROGRESS_LOG_PERCENTAGE_THRESHOLD;

        if (shouldLog)
            _lastProgressLogByNodeId[nodeId] = progress;

        return shouldLog;
    }

    private async Task PersistBufferedProgressAsync(
        IReaparrDbContext dbContext,
        DownloadTaskKey key,
        CancellationToken cancellationToken
    )
    {
        if (
            !_progressByNodeId.TryGetValue(key.Id, out var bufferedProgress)
            || bufferedProgress.Progress is not { } progress
            || !IsCurrentProgress(key.Id, progress)
        )
            return;

        var updated = await dbContext.UpdateDownloadProgress(
            bufferedProgress.Key,
            progress,
            bufferedProgress.Snapshot,
            cancellationToken
        );

        if (updated == 1 && ShouldPersistProgressDebug(key.Id, progress))
            await WriteProgressJourneyLogAsync(dbContext, key, progress, cancellationToken);

        _progressByNodeId.AddOrUpdate(
            key.Id,
            _ => BufferedProgressUpdate.FromStatus(key),
            (_, _) => BufferedProgressUpdate.FromStatus(key)
        );
    }

    private void ResetProgressJourneyTrackingIfNeeded(Guid nodeId, DownloadStatus newStatus)
    {
        if (newStatus is DownloadStatus.Queued or DownloadStatus.Restarting or DownloadStatus.Downloading)
        {
            _finalizedProgressNodes.TryRemove(nodeId, out _);
            _lastProgressLogByNodeId.TryRemove(nodeId, out _);
        }
    }

    private static async Task<string?> GetTaskDisplayNameAsync(
        IReaparrDbContext dbContext,
        DownloadTaskKey key,
        CancellationToken cancellationToken
    )
    {
        return key.Type switch
        {
            DownloadTaskType.Movie => await dbContext
                .DownloadTaskMovie.Where(x => x.Id == key.Id)
                .Select(x => x.Title)
                .FirstOrDefaultAsync(cancellationToken),
            DownloadTaskType.MovieData => await dbContext
                .DownloadTaskMovieFile.Where(x => x.Id == key.Id)
                .Select(x => x.FileName)
                .FirstOrDefaultAsync(cancellationToken),
            DownloadTaskType.TvShow => await dbContext
                .DownloadTaskTvShow.Where(x => x.Id == key.Id)
                .Select(x => x.Title)
                .FirstOrDefaultAsync(cancellationToken),
            DownloadTaskType.Season => await dbContext
                .DownloadTaskTvShowSeason.Where(x => x.Id == key.Id)
                .Select(x => x.Title)
                .FirstOrDefaultAsync(cancellationToken),
            DownloadTaskType.Episode => await dbContext
                .DownloadTaskTvShowEpisode.Where(x => x.Id == key.Id)
                .Select(x => x.Title)
                .FirstOrDefaultAsync(cancellationToken),
            DownloadTaskType.EpisodeData => await dbContext
                .DownloadTaskTvShowEpisodeFile.Where(x => x.Id == key.Id)
                .Select(x => x.FileName)
                .FirstOrDefaultAsync(cancellationToken),
            DownloadTaskType.PhotoFolder => await dbContext
                .DownloadTaskPhotoFolders.Where(x => x.Id == key.Id)
                .Select(x => x.Title)
                .FirstOrDefaultAsync(cancellationToken),
            DownloadTaskType.PhotoAsset => await dbContext
                .DownloadTaskPhotoImageFiles.Where(x => x.Id == key.Id)
                .Select(x => x.FileName)
                .FirstOrDefaultAsync(cancellationToken),
            DownloadTaskType.MusicArtist => await dbContext
                .DownloadTaskMusicArtists.Where(x => x.Id == key.Id)
                .Select(x => x.Title)
                .FirstOrDefaultAsync(cancellationToken),
            DownloadTaskType.MusicAlbum => await dbContext
                .DownloadTaskMusicAlbums.Where(x => x.Id == key.Id)
                .Select(x => x.Title)
                .FirstOrDefaultAsync(cancellationToken),
            DownloadTaskType.MusicTrack => await dbContext
                .DownloadTaskMusicTracks.Where(x => x.Id == key.Id)
                .Select(x => x.Title)
                .FirstOrDefaultAsync(cancellationToken),
            DownloadTaskType.MusicTrackData => await dbContext
                .DownloadTaskMusicTrackFiles.Where(x => x.Id == key.Id)
                .Select(x => x.FileName)
                .FirstOrDefaultAsync(cancellationToken),
            DownloadTaskType.OtherVideo => await dbContext
                .DownloadTaskOtherVideos.Where(x => x.Id == key.Id)
                .Select(x => x.Title)
                .FirstOrDefaultAsync(cancellationToken),
            DownloadTaskType.OtherVideoData => await dbContext
                .DownloadTaskOtherVideoFiles.Where(x => x.Id == key.Id)
                .Select(x => x.FileName)
                .FirstOrDefaultAsync(cancellationToken),
            _ => null,
        };
    }

    private static async Task<List<DownloadTaskGeneric>> GetDownloadProgressRootTasksAsync(
        IReaparrDbContext dbContext,
        IReadOnlyCollection<DownloadTaskKey> rootKeys,
        CancellationToken cancellationToken
    )
    {
        if (rootKeys.Count == 0)
            return [];

        var movieRootIds = rootKeys.Where(x => x.Type == DownloadTaskType.Movie).Select(x => x.Id).Distinct().ToList();
        var tvShowRootIds = rootKeys
            .Where(x => x.Type == DownloadTaskType.TvShow)
            .Select(x => x.Id)
            .Distinct()
            .ToList();
        var photoFolderRootIds = rootKeys
            .Where(x => x.Type == DownloadTaskType.PhotoFolder)
            .Select(x => x.Id)
            .Distinct()
            .ToList();

        var musicArtistRootIds = rootKeys
            .Where(x => x.Type == DownloadTaskType.MusicArtist)
            .Select(x => x.Id)
            .Distinct()
            .ToList();
        var otherVideoRootIds = rootKeys
            .Where(x => x.Type == DownloadTaskType.OtherVideo)
            .Select(x => x.Id)
            .Distinct()
            .ToList();

        var rootTasks = new List<DownloadTaskGeneric>(
            movieRootIds.Count
                + tvShowRootIds.Count
                + photoFolderRootIds.Count
                + musicArtistRootIds.Count
                + otherVideoRootIds.Count
        );

        if (movieRootIds.Count > 0)
        {
            var movieRoots = await dbContext
                .DownloadTaskMovie.AsNoTracking()
                .AsSplitQuery()
                .Where(x => movieRootIds.Contains(x.Id))
                .Include(x => x.Children)
                .ToListAsync(cancellationToken);

            foreach (var movie in movieRoots)
            {
                var generic = movie.ToGeneric();
                rootTasks.Add(generic);
            }
        }

        if (tvShowRootIds.Count > 0)
        {
            var tvShowRoots = await dbContext
                .DownloadTaskTvShow.AsNoTracking()
                .AsSplitQuery()
                .Where(x => tvShowRootIds.Contains(x.Id))
                .Include(x => x.Children)
                    .ThenInclude(x => x.Children)
                        .ThenInclude(x => x.Children)
                .ToListAsync(cancellationToken);

            foreach (var show in tvShowRoots)
            {
                var generic = show.ToGeneric();
                rootTasks.Add(generic);
            }
        }

        foreach (var rootKey in rootKeys.Where(x => x.Type == DownloadTaskType.PhotoFolder).DistinctBy(x => x.Id))
        {
            var generic = await dbContext.GetDownloadTaskAsync(rootKey, cancellationToken);
            if (generic is null)
                continue;

            generic.Calculate();
            rootTasks.Add(generic);
        }
        if (musicArtistRootIds.Count > 0)
        {
            var musicRoots = await dbContext
                .DownloadTaskMusicArtists.AsSplitQuery()
                .Where(x => musicArtistRootIds.Contains(x.Id))
                .Include(x => x.Children)
                    .ThenInclude(x => x.Children)
                        .ThenInclude(x => x.Children)
                .ToListAsync(cancellationToken);
            foreach (var artist in musicRoots)
            {
                var generic = artist.ToGeneric();
                rootTasks.Add(generic);
            }
        }

        if (otherVideoRootIds.Count > 0)
        {
            var otherRoots = await dbContext
                .DownloadTaskOtherVideos.AsSplitQuery()
                .Where(x => otherVideoRootIds.Contains(x.Id))
                .Include(x => x.Children)
                .ToListAsync(cancellationToken);
            foreach (var video in otherRoots)
            {
                var generic = video.ToGeneric();
                rootTasks.Add(generic);
            }
        }

        return rootTasks;
    }
}
