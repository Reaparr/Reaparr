using System.Reactive.Linq;
using System.Reactive.Subjects;
using NodaTime;

namespace Reaparr.Application;

public sealed partial class ServerDownloadCalendar
{
    private const long BYTES_PER_KILOBYTE = 1024L;

    private readonly SemaphoreSlim _allocationGate = new(1, 1);
    private readonly BehaviorSubject<IReadOnlyDictionary<string, long>> _scheduledLimits = new(
        new Dictionary<string, long>(StringComparer.Ordinal)
    );
    private readonly Dictionary<int, bool> _throttledServers = new();

    /// <inheritdoc />
    public long GetEffectiveDownloadSpeedLimit(string machineIdentifier) =>
        _scheduledLimits.Value.GetValueOrDefault(machineIdentifier);

    /// <inheritdoc />
    public IObservable<long> GetEffectiveDownloadSpeedLimitObservable(string machineIdentifier) =>
        _scheduledLimits.Select(limits => limits.GetValueOrDefault(machineIdentifier)).DistinctUntilChanged();

    /// <inheritdoc />
    public async Task<Result> UpdateScheduledLimitsAsync(
        DateTimeOffset? localTime = null,
        CancellationToken cancellationToken = default
    )
    {
        if (localTime == DateTimeOffset.MinValue)
            return Result.Fail("LocalTime must not be empty.").LogError();

        return await Result.Try(async Task<Result> () =>
        {
            await _allocationGate.WaitAsync(cancellationToken);
            try
            {
                return await ApplyAsync(localTime, cancellationToken);
            }
            finally
            {
                _allocationGate.Release();
            }
        });
    }

    private async Task<Result> ApplyAsync(DateTimeOffset? localTime, CancellationToken cancellationToken)
    {
        var globalSchedule = _settings.DownloadManagerSettings.DownloadSchedule;
        if (!DownloadSchedule.IsValidDays(globalSchedule.Days))
            return Result.Fail("The saved download schedule contains invalid change points or limits").LogError();

        var hasEnabledServerSchedule = HasEnabledServerSchedule();
        if (!globalSchedule.Enabled && !hasEnabledServerSchedule)
        {
            _log.Here().Debug("Clearing scheduled download limits because no download schedule is enabled");
            var clearResult = Result.Try(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                SetScheduledDownloadSpeedLimits(new Dictionary<string, long>(StringComparer.Ordinal));
                PublishThrottleChanges([]);
            });
            return clearResult.LogIfFailed();
        }

        var now = localTime ?? _clock.GetUtcNow();
        var appZone = _settings.DateTimeSettings.TimeZone;
        var globalPoint =
            localTime is { } explicitLocalTime && globalSchedule.Enabled
                ? EvaluatePointAt(globalSchedule, LocalDateTime.FromDateTime(explicitLocalTime.DateTime))
                : GetCurrentPoint(globalSchedule, appZone, null, now);

        _log.Here().Debug("Applying download schedule at {Time} in {TimeZone}", now, appZone);

        var result = await Result.Try(async Task () =>
        {
            var allocations = new Dictionary<string, long>(StringComparer.Ordinal);
            List<(int ServerId, bool IsCustom)> grants = [];
            if (globalPoint is > 0 || hasEnabledServerSchedule)
            {
                var activeServers = await GetActiveDownloadingServersAsync(cancellationToken);
                var customSchedules = BuildCustomScheduleLookup();
                var inheritingServers = new List<string>(activeServers.Count);

                foreach (var (serverId, machineIdentifier, locationTimeZone) in activeServers)
                {
                    if (customSchedules.GetValueOrDefault(machineIdentifier) is { Enabled: true } customSchedule)
                    {
                        var customPoint = GetCurrentPoint(customSchedule, appZone, locationTimeZone, now);
                        if (customPoint is > 0)
                        {
                            allocations.Add(machineIdentifier, customPoint.Value * BYTES_PER_KILOBYTE);
                            grants.Add((serverId, true));
                        }
                    }
                    else if (globalPoint is > 0)
                    {
                        inheritingServers.Add(machineIdentifier);
                        grants.Add((serverId, false));
                    }
                }

                if (globalPoint is > 0)
                    AllocateGlobalBudget(inheritingServers, globalPoint.Value, allocations);
            }

            cancellationToken.ThrowIfCancellationRequested();
            SetScheduledDownloadSpeedLimits(allocations);
            PublishThrottleChanges(grants);
        });

        return result.LogIfFailed();
    }

    private async Task<
        List<(int ServerId, string MachineIdentifier, string? LocationTimeZone)>
    > GetActiveDownloadingServersAsync(CancellationToken cancellationToken)
    {
        using var dbContext = await _dbContextFactory.CreateAsync();
        var activeServerIds = dbContext
            .DownloadTaskMovieFile.Where(x => x.DownloadStatus == DownloadStatus.Downloading)
            .Select(x => x.PlexServerId)
            .Union(
                dbContext
                    .DownloadTaskTvShowEpisodeFile.Where(x => x.DownloadStatus == DownloadStatus.Downloading)
                    .Select(x => x.PlexServerId)
            )
            .Union(
                dbContext
                    .DownloadTaskMusicTrackFiles.Where(x => x.DownloadStatus == DownloadStatus.Downloading)
                    .Select(x => x.PlexServerId)
            )
            .Union(
                dbContext
                    .DownloadTaskPhotoImageFiles.Where(x => x.DownloadStatus == DownloadStatus.Downloading)
                    .Select(x => x.PlexServerId)
            )
            .Union(
                dbContext
                    .DownloadTaskOtherVideoFiles.Where(x => x.DownloadStatus == DownloadStatus.Downloading)
                    .Select(x => x.PlexServerId)
            );

        var active = await dbContext
            .PlexServers.Where(x => activeServerIds.Contains(x.Id) && !x.IsDownloadsPausedByUser)
            .Select(x => new
            {
                x.Id,
                x.MachineIdentifier,
                x.LocationTimeZone,
            })
            .ToListAsync(cancellationToken);

        return active.ConvertAll(x => (x.Id, x.MachineIdentifier, x.LocationTimeZone));
    }

    private static void AllocateGlobalBudget(
        List<string> participants,
        int globalLimitKb,
        Dictionary<string, long> allocations
    )
    {
        // Give any leftover bytes to the last servers in a stable order.
        participants.Sort(StringComparer.Ordinal);
        var remaining = globalLimitKb * BYTES_PER_KILOBYTE;
        var count = participants.Count;

        foreach (var participant in participants)
        {
            var share = remaining / count;
            // Download engines interpret zero as Unlimited, not as a zero-byte grant.
            if (share == 0)
                throw new InvalidOperationException(
                    "The scheduled budget cannot give every downloading server at least one byte per second."
                );

            allocations.Add(participant, share);
            remaining -= share;
            count--;
        }
    }

    private void PublishThrottleChanges(List<(int ServerId, bool IsCustom)> grants)
    {
        // A shared budget can change every time a peer starts or finishes without changing policy.
        foreach (var (serverId, custom) in grants)
        {
            if (_throttledServers.Remove(serverId, out var previous))
            {
                if (previous == custom)
                    continue;
                _telemetry.ScheduleEnforcementChanged(serverId, previous, TelemetryAction.LimitRemoved);
            }
            _telemetry.ScheduleEnforcementChanged(serverId, custom, TelemetryAction.Throttled);
        }
        foreach (var (serverId, custom) in _throttledServers)
            _telemetry.ScheduleEnforcementChanged(serverId, custom, TelemetryAction.LimitRemoved);
        _throttledServers.Clear();
        foreach (var (serverId, custom) in grants)
            _throttledServers.Add(serverId, custom);
    }

    // Publication transfers ownership of the complete allocation, including an empty one to clear stale grants.
    internal void SetScheduledDownloadSpeedLimits(Dictionary<string, long> limits)
    {
        foreach (var limit in limits.Values)
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit, nameof(limits));

        _scheduledLimits.OnNext(limits);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _scheduledLimits.Dispose();
        _allocationGate.Dispose();
    }
}
