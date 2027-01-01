using System.Collections.Concurrent;

namespace Reaparr.Application;

/// <summary>
/// The DownloadQueue is responsible for deciding which downloadTask is handled.
/// </summary>
public class DownloadQueue : IDownloadQueue
{
    /// <summary>
    /// Cooldown applied after a task is picked by the queue. This prevents a fast-failing
    /// task from being selected repeatedly in a tight listener-triggered loop.
    /// </summary>
    private static readonly TimeSpan _retryCooldown = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan _maxRetryCooldown = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan _jobReleaseCheckDelay = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan _pauseRetryDelay = TimeSpan.FromSeconds(5);
    private static readonly DownloadStatus[] _retryBackoffStatuses =
    [
        DownloadStatus.Error,
        DownloadStatus.StorageError,
        DownloadStatus.ServerUnreachable,
        DownloadStatus.DownloadClientError,
    ];
    private static readonly DownloadStatus[] _candidateStatuses =
    [
        DownloadStatus.Downloading,
        DownloadStatus.AutoPaused,
        DownloadStatus.ServerUnreachable,
        DownloadStatus.DownloadClientError,
        DownloadStatus.Error,
        DownloadStatus.StorageError,
        DownloadStatus.Queued,
    ];

    private readonly ILogger _log;
    private readonly IReaparrDbContextFactory _dbContextFactory;
    private readonly IDownloadTaskScheduler _downloadTaskScheduler;
    private readonly DownloadAdmission _admission;
    private readonly IServerDownloadCalendar _calendar;
    private readonly ICommandExecutor _commandExecutor;
    private readonly TimeProvider _timeProvider;
    private readonly ITelemetry _telemetry;
    private Task? _workerTask;

    private readonly ConcurrentDictionary<Guid, DateTimeOffset> _retryCooldownUntil = new();
    private readonly Dictionary<int, DateTimeOffset> _serverChecksAt = new();
    private readonly Dictionary<int, bool> _scheduleHolds = new();
    private readonly ConcurrentDictionary<Guid, (int ServerId, long DataReceived, TimeSpan Delay)> _retryBackoff =
        new();

    public DownloadQueue(
        ILogger log,
        IReaparrDbContextFactory dbContextFactory,
        IDownloadTaskScheduler downloadTaskScheduler,
        DownloadAdmission admission,
        IServerDownloadCalendar calendar,
        ICommandExecutor commandExecutor,
        TimeProvider timeProvider,
        ITelemetry telemetry
    )
    {
        _log = log.ForContext<DownloadQueue>();
        _dbContextFactory = dbContextFactory;
        _downloadTaskScheduler = downloadTaskScheduler;
        _admission = admission;
        _calendar = calendar;
        _commandExecutor = commandExecutor;
        _timeProvider = timeProvider;
        _telemetry = telemetry;
    }

    public bool IsBusy => _admission.Checks.Reader.Count > 0;

    public IDisposable DeferChecks(IEnumerable<int> plexServerIds) =>
        new System.Reactive.Disposables.CompositeDisposable(plexServerIds.Distinct().Select(_admission.DeferQueue));

    public Result Setup() => Setup(CancellationToken.None);

    public Result Setup(CancellationToken cancellationToken)
    {
        if (_workerTask is not null)
            return Result.Ok();

        _workerTask = Task.Run(
            async () =>
            {
                var result = await Result.Try(async Task () =>
                {
                    while (!cancellationToken.IsCancellationRequested)
                    {
                        var check = await ReadNextServerAsync(cancellationToken);
                        using var scope = _telemetry.BeginDownloadQueueCheck(
                            check.Parent,
                            check.SessionId,
                            check.ServerId
                        );
                        // A thrown probe must not consume a pending wake-up. A returned result owns its next deadline.
                        if (check.Timed && !cancellationToken.IsCancellationRequested)
                            _serverChecksAt.TryAdd(check.ServerId, _timeProvider.GetUtcNow() + _pauseRetryDelay);
                        var hadDeadline = _serverChecksAt.TryGetValue(check.ServerId, out var deadline);
                        var queueResult = await Result.Try(async Task () =>
                        {
                            var outcome = await CheckDownloadQueueServer(check.ServerId, cancellationToken);
                            if (outcome.IsCancelledOrFailed)
                                outcome.ToResult().LogWarning();
                        });
                        if (queueResult.IsCancelledOrFailed)
                        {
                            if (
                                hadDeadline
                                && (!_serverChecksAt.TryGetValue(check.ServerId, out var next) || deadline < next)
                            )
                                _serverChecksAt[check.ServerId] = deadline;
                            queueResult.LogWarning();
                        }
                    }
                });

                if (result.IsCancelled && cancellationToken.IsCancellationRequested)
                    return;

                if (result.IsCancelled)
                    result.LogWarning();
                else if (result.IsFailed)
                    result.LogError();
            },
            CancellationToken.None
        );
        return Result.Ok();
    }

    public Task WaitForShutdownAsync(CancellationToken cancellationToken) =>
        _workerTask?.WaitAsync(cancellationToken) ?? Task.CompletedTask;

    private async Task<DownloadAdmission.ServerCheck> ReadNextServerAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            var now = _timeProvider.GetUtcNow();
            DateTimeOffset? nextRetryAt = null;
            foreach (var (serverId, retryAt) in _serverChecksAt)
            {
                if (retryAt <= now)
                {
                    _serverChecksAt.Remove(serverId);
                    _admission.Checks.Writer.TryWrite(
                        new DownloadAdmission.ServerCheck(serverId, default, null, Timed: true)
                    );
                }
                else if (nextRetryAt is null || retryAt < nextRetryAt)
                    nextRetryAt = retryAt;
            }

            foreach (var (taskId, retryAt) in _retryCooldownUntil)
            {
                if (retryAt <= now)
                    _retryCooldownUntil.TryRemove(new KeyValuePair<Guid, DateTimeOffset>(taskId, retryAt));
                else if (nextRetryAt is null || retryAt < nextRetryAt)
                    nextRetryAt = retryAt;
            }

            if (nextRetryAt is null || _admission.Checks.Reader.TryPeek(out _))
                return await _admission.Checks.Reader.ReadAsync(cancellationToken);

            using var waitCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            try
            {
                var queuedWork = _admission.Checks.Reader.WaitToReadAsync(waitCancellation.Token).AsTask();
                var cooldownElapsed = Task.Delay(nextRetryAt.Value - now, _timeProvider, waitCancellation.Token);
                var completed = await Task.WhenAny(queuedWork, cooldownElapsed);
                await completed;
            }
            finally
            {
                await waitCancellation.CancelAsync();
            }
        }
    }

    /// <summary>
    /// Check the DownloadQueue for downloadTasks which can be started.
    /// </summary>
    public async Task<Result> CheckDownloadQueue(List<int> plexServerIds, CancellationToken cancellationToken = default)
    {
        if (!plexServerIds.Any())
            return ResultExtensions.IsEmpty(nameof(plexServerIds)).LogWarning();

        _log.Here()
            .Verbose(
                "Adding {PlexServerIdsCount} {NameOfPlexServer}s to the DownloadQueue to check for the next download",
                plexServerIds.Count,
                nameof(PlexServer)
            );
        var activity = Activity.Current;
        var parent = activity?.Context ?? default;
        var sessionId = Telemetry.GetActivityTag(activity, TelemetryProtocol.SessionIdTag);
        foreach (var plexServerId in plexServerIds)
            await _admission.Checks.Writer.WriteAsync(
                new DownloadAdmission.ServerCheck(plexServerId, parent, sessionId),
                cancellationToken
            );

        return Result.Ok();
    }

    /// <inheritdoc />
    public async Task<Result> CheckDownloadQueueForAllServers(CancellationToken cancellationToken)
    {
        using var dbContext = await _dbContextFactory.CreateAsync();

        var plexServerIds = await dbContext.PlexServers.AsNoTracking().Select(x => x.Id).ToListAsync(cancellationToken);

        if (!plexServerIds.Any())
            return Result.Ok();

        return await CheckDownloadQueue(plexServerIds, cancellationToken);
    }

    internal async Task<Result<DownloadTaskGeneric?>> CheckDownloadQueueServer(
        int plexServerId,
        CancellationToken cancellationToken = default
    )
    {
        if (plexServerId <= 0)
            return ResultExtensions.IsInvalidId(nameof(plexServerId), plexServerId);

        // Create a new DbContext for this operation to avoid threading issues
        using var dbContext = await _dbContextFactory.CreateAsync();

        var serverQuery = dbContext
            .PlexServers.Where(x => x.Id == plexServerId && !x.IsDownloadsPausedByUser)
            .Select(x => new
            {
                x.Name,
                x.MachineIdentifier,
                x.LocationTimeZone,
                IsOnline = x.ServerStatus.Any(status => status.IsSuccessful),
            });
        var server = await serverQuery.SingleOrDefaultAsync(CancellationToken.None);
        _serverChecksAt.Remove(plexServerId, out var previousCheck);
        if (server is null)
        {
            _scheduleHolds.Remove(plexServerId);
            return Result.Ok();
        }

        var plexServerName = server.Name;
        var schedule = _calendar.GetQueueState(server.MachineIdentifier, server.LocationTimeZone);
        // Arm both edges, including when a job is already running or there is nothing to download.
        if (schedule.NextChangeAt is { } transition)
            _serverChecksAt[plexServerId] = transition;
        if (
            _scheduleHolds.TryGetValue(plexServerId, out var custom)
            && (!schedule.IsPaused || custom != schedule.IsCustom)
        )
        {
            _scheduleHolds.Remove(plexServerId);
            _telemetry.ScheduleEnforcementChanged(plexServerId, custom, TelemetryAction.Released);
        }
        if (schedule.IsPaused)
        {
            if (_scheduleHolds.TryAdd(plexServerId, schedule.IsCustom))
                _telemetry.ScheduleEnforcementChanged(plexServerId, schedule.IsCustom, TelemetryAction.Blocked);
            var paused = await _commandExecutor.Send(
                new PausePlexServerDownloadsCommand(plexServerId) { IsCustomSchedule = schedule.IsCustom },
                cancellationToken
            );
            if (paused.IsCancelledOrFailed && !cancellationToken.IsCancellationRequested)
            {
                var retryAt = _timeProvider.GetUtcNow() + _pauseRetryDelay;
                if (schedule.NextChangeAt is not { } opening || retryAt < opening)
                    _serverChecksAt[plexServerId] = retryAt;
            }
            return paused.ToResult<DownloadTaskGeneric?>();
        }

        // Check if the server is online
        if (!server.IsOnline)
        {
            return Result.Fail(
                "PlexServer {PlexServerName} is offline; cannot check the download queue",
                plexServerName
            );
        }

        // The idle check and scheduling must be atomic with respect to a manual start on this server.
        using var admission = _admission.TryEnterQueue(plexServerId);
        if (admission is null)
            return Result.Ok<DownloadTaskGeneric?>(null);

        var activeDownloadTaskKeys = await _downloadTaskScheduler.GetCurrentlyDownloadingKeysByServer(plexServerId);
        if (
            await DeferForActiveDownloadAsync(
                dbContext,
                plexServerId,
                activeDownloadTaskKeys,
                previousCheck,
                cancellationToken
            )
        )
        {
            return Result.Fail("Cannot select the next download task because server is already downloading one");
        }

        _log.Here()
            .Verbose(
                "Checking {NameOfPlexServer}: {PlexServerName} for the next download to start",
                nameof(PlexServer),
                plexServerName
            );
        var downloadTasks = await dbContext.GetDownloadQueueCandidatesAsync(
            plexServerId,
            _candidateStatuses,
            cancellationToken
        );
        PruneRetryBackoff(plexServerId, downloadTasks);
        var nextDownloadTaskResult = GetNextDownloadTask(downloadTasks, out var nextRetryAt);
        if (nextDownloadTaskResult.IsCancelledOrFailed)
            return nextDownloadTaskResult;

        if (nextDownloadTaskResult.Value is not { } nextTask)
        {
            if (nextRetryAt is { } retry && (schedule.NextChangeAt is not { } edge || retry < edge))
                _serverChecksAt[plexServerId] = retry;

            _log.Here().Verbose("No available download tasks for {PlexServerName}", plexServerName);
            return Result.Ok<DownloadTaskGeneric?>(null);
        }

        // A pause, disable or disconnect can win while the scheduler and candidate queries are in flight.
        var current = await serverQuery.SingleOrDefaultAsync(CancellationToken.None);
        if (current is null)
            return Result.Ok();
        if (!current.IsOnline)
            return Result.Fail("PlexServer {PlexServerName} is offline; cannot start the download", current.Name);

        if (_calendar.IsPausedBySchedule(current.MachineIdentifier, current.LocationTimeZone))
            return Result.Ok();

        var scheduled = await ScheduleDownloadWithCooldownAsync(nextTask, cancellationToken);
        if (scheduled.IsCancelledOrFailed)
        {
            // The worker may have consumed this server's deadline before selection reached a cooled sibling.
            foreach (var sibling in downloadTasks.Flatten(x => x.Children))
            {
                if (
                    sibling.IsDownloadable
                    && sibling.Id != nextTask.Id
                    && _retryCooldownUntil.TryGetValue(sibling.Id, out var until)
                    && (nextRetryAt is null || until < nextRetryAt)
                )
                    nextRetryAt = until;
            }
            if (nextRetryAt is { } retry && (schedule.NextChangeAt is not { } edge || retry < edge))
                _serverChecksAt[plexServerId] = retry;
        }
        return scheduled;
    }

    private async ValueTask<Result<DownloadTaskGeneric?>> ScheduleDownloadWithCooldownAsync(
        DownloadTaskGeneric nextDownloadTask,
        CancellationToken cancellationToken
    )
    {
        var schedulingResult = await _downloadTaskScheduler.StartDownloadTaskJob(
            nextDownloadTask.ToKey(),
            cancellationToken
        );
        if (schedulingResult.IsFailed)
            return schedulingResult.ToResult<DownloadTaskGeneric?>().LogIfFailed();

        var cooldown = GetRetryCooldown(nextDownloadTask);
        _retryCooldownUntil[nextDownloadTask.Id] = _timeProvider.GetUtcNow() + cooldown;
        _log.Here()
            .Debug(
                "Scheduled download task {DownloadTaskId} ({NextDownloadTaskFullTitle}); retry cooldown {Cooldown}",
                nextDownloadTask.Id,
                nextDownloadTask.FullTitle,
                cooldown
            );
        return Result.Ok<DownloadTaskGeneric?>(nextDownloadTask);
    }

    private async Task<bool> DeferForActiveDownloadAsync(
        IReaparrDbContext dbContext,
        int serverId,
        IReadOnlyList<DownloadTaskKey> activeKeys,
        DateTimeOffset previousCheck,
        CancellationToken cancellationToken
    )
    {
        if (activeKeys.Count == 0)
            return false;

        var files = await dbContext.GetDownloadTaskFilesAsync(activeKeys, cancellationToken);
        var blocked = files.Count != activeKeys.Count;
        foreach (var file in files)
        {
            // A live download will signal completion itself. Do not poll it during transfer.
            if (file.PlexServerId == serverId && file.DownloadStatus == DownloadStatus.Downloading)
                return true;

            blocked |=
                file.PlexServerId != serverId
                || file.DownloadStatus.ToDownloadTaskPhase()
                    is not (DownloadTaskPhase.FileTransfer or DownloadTaskPhase.Completed);
        }

        if (!blocked)
            return false;

        // The listener can request the last queue check before Quartz releases the failed job.
        // Recheck the scheduler, not the download itself: file cooldowns still apply.
        var now = _timeProvider.GetUtcNow();
        var retryAt = now + _jobReleaseCheckDelay;
        if (previousCheck > now && previousCheck < retryAt)
            retryAt = previousCheck;
        if (!_serverChecksAt.TryGetValue(serverId, out var pending) || retryAt < pending)
        {
            _serverChecksAt[serverId] = retryAt;
            _log.Here()
                .Debug(
                    "Rechecking download queue for server {PlexServerId} at {RetryAt} after active jobs {ActiveKeys}",
                    serverId,
                    retryAt,
                    activeKeys
                );
        }

        return true;
    }

    private void PruneRetryBackoff(int serverId, List<DownloadTaskGeneric> candidates)
    {
        if (_retryBackoff.IsEmpty)
            return;

        var stale = new HashSet<Guid>();
        foreach (var (id, state) in _retryBackoff)
            if (state.ServerId == serverId)
                stale.Add(id);

        KeepCandidates(candidates);
        foreach (var id in stale)
        {
            _retryBackoff.TryRemove(id, out _);
            _retryCooldownUntil.TryRemove(id, out _);
        }

        void KeepCandidates(List<DownloadTaskGeneric> tasks)
        {
            foreach (var task in tasks)
            {
                if (stale.Count == 0)
                    break;
                if (task.Children.Count > 0)
                    KeepCandidates(task.Children);
                else if (
                    task.DownloadStatus == DownloadStatus.Downloading
                    || _retryBackoffStatuses.Contains(task.DownloadStatus)
                )
                {
                    if (!stale.Remove(task.Id) || !_retryBackoff.TryGetValue(task.Id, out var previous))
                        continue;

                    // An in-flight retry is not a manual restart. Only progress shortens its existing deadline.
                    if (task.DataReceived > previous.DataReceived)
                    {
                        _retryBackoff.TryRemove(task.Id, out _);
                        if (_retryCooldownUntil.TryGetValue(task.Id, out var until))
                            _retryCooldownUntil[task.Id] = until - previous.Delay + _retryCooldown;
                    }
                }
            }
        }
    }

    private bool IsInRetryCooldown(DownloadTaskGeneric task, ref DateTimeOffset? nextRetryAt)
    {
        if (!_retryCooldownUntil.TryGetValue(task.Id, out var until))
            return false;

        if (_timeProvider.GetUtcNow() >= until)
        {
            _retryCooldownUntil.TryRemove(task.Id, out _);
            return false;
        }

        nextRetryAt = nextRetryAt is null || until < nextRetryAt ? until : nextRetryAt;
        return true;
    }

    /// <summary>
    /// Computes the cooldown before the same task may be picked again. Fresh or user-driven
    /// attempts use the base cooldown; consecutive automatic failure retries back off
    /// progressively up to <see cref="_maxRetryCooldown"/>. The progression resets when the
    /// task received new data since the previous attempt (actual progress) or returned to a
    /// non-failure status such as a manual restart's Queued state.
    /// </summary>
    private TimeSpan GetRetryCooldown(DownloadTaskGeneric downloadTask)
    {
        if (!_retryBackoffStatuses.Contains(downloadTask.DownloadStatus))
            return _retryCooldown;

        var delay = _retryCooldown;
        if (
            _retryBackoff.TryGetValue(downloadTask.Id, out var previous)
            && downloadTask.DataReceived <= previous.DataReceived
        )
            delay = TimeSpan.FromTicks(Math.Min(previous.Delay.Ticks * 2, _maxRetryCooldown.Ticks));

        _retryBackoff[downloadTask.Id] = new(downloadTask.PlexServerId, downloadTask.DataReceived, delay);
        return delay;
    }

    /// <summary>
    /// Determines the next downloadable <see cref="DownloadTaskGeneric"/> to be executed.
    /// </summary>
    /// <param name="downloadTasks"> The list of downloadTasks to check for the next downloadable task.</param>
    /// <param name="nextRetryAt">The earliest cooldown blocking otherwise eligible work.</param>
    /// <returns> The next downloadable <see cref="DownloadTaskGeneric"/> to be executed.</returns>
    internal Result<DownloadTaskGeneric?> GetNextDownloadTask(
        ICollection<DownloadTaskGeneric> downloadTasks,
        out DateTimeOffset? nextRetryAt
    )
    {
        nextRetryAt = null;
        foreach (var status in _candidateStatuses)
        {
            var task = FindFirstLeafByStatus(
                downloadTasks,
                status,
                ref nextRetryAt,
                status is not (DownloadStatus.Downloading or DownloadStatus.AutoPaused)
            );
            if (task is null)
                continue;
            if (status == DownloadStatus.Downloading)
                return Result.Fail<DownloadTaskGeneric?>("There is already a downloadTask downloading");

            // Keep the interrupted file first, even if a short server pause ends during its cooldown.
            if (status == DownloadStatus.AutoPaused && IsInRetryCooldown(task, ref nextRetryAt))
                return Result.Ok<DownloadTaskGeneric?>(null);

            return Result.Ok<DownloadTaskGeneric?>(task);
        }

        return Result.Ok<DownloadTaskGeneric?>(null);
    }

    private DownloadTaskGeneric? FindFirstLeafByStatus(
        IEnumerable<DownloadTaskGeneric> downloadTasks,
        DownloadStatus status,
        ref DateTimeOffset? nextRetryAt,
        bool skipCooldown
    )
    {
        foreach (var downloadTask in downloadTasks)
        {
            if (downloadTask.Children.Any())
            {
                var childTask = FindFirstLeafByStatus(downloadTask.Children, status, ref nextRetryAt, skipCooldown);
                if (childTask is not null)
                    return childTask;

                continue;
            }

            if (
                downloadTask.IsDownloadable
                && !downloadTask.RestartCleanupRequired
                && downloadTask.DownloadStatus == status
                && (!skipCooldown || !IsInRetryCooldown(downloadTask, ref nextRetryAt))
            )
                return downloadTask;
        }

        return null;
    }
}
