using NodaTime;
using NodaTime.TimeZones;

namespace Reaparr.Application;

/// <summary>
/// Resolves the active week and wall clock for admission, queue transitions, speed limits and server status.
/// </summary>
public sealed partial class ServerDownloadCalendar : IServerDownloadCalendar, IDownloadSpeedLimitProvider, IDisposable
{
    private const int MINUTES_PER_DAY = 24 * 60;

    // Covers a full week plus a skipped DST slot occurring in the following week.
    private const int MAX_SEARCH_DAYS = 15;

    private readonly ILogger _log;
    private readonly IUserSettings _settings;
    private readonly IReaparrDbContextFactory _dbContextFactory;
    private readonly TimeProvider _clock;
    private readonly ITelemetry _telemetry;

    public ServerDownloadCalendar(
        ILogger log,
        IUserSettings settings,
        IReaparrDbContextFactory dbContextFactory,
        TimeProvider clock,
        ITelemetry telemetry
    )
    {
        _log = log.ForContext<ServerDownloadCalendar>();
        _settings = settings;
        _dbContextFactory = dbContextFactory;
        _clock = clock;
        _telemetry = telemetry;
    }

    #region IServerDownloadCalendar Queries

    /// <inheritdoc />
    public ServerDownloadScheduleStatusDTO? GetStatus(string machineIdentifier, string? detectedTimeZone)
    {
        var schedule = GetEffectiveSchedule(machineIdentifier);
        return schedule.Enabled
            ? Evaluate(schedule, _settings.DateTimeSettings.TimeZone, detectedTimeZone, _clock.GetUtcNow())
            : null;
    }

    /// <inheritdoc />
    public IReadOnlyDictionary<string, ServerDownloadScheduleStatusDTO?> GetStatuses(
        IReadOnlyCollection<PlexServer> servers
    )
    {
        var globalSchedule = _settings.DownloadManagerSettings.DownloadSchedule;
        if (servers.Count == 0 || (!globalSchedule.Enabled && !HasEnabledServerSchedule()))
            return new Dictionary<string, ServerDownloadScheduleStatusDTO?>(StringComparer.Ordinal);

        var customSchedules = BuildCustomScheduleLookup();
        var now = _clock.GetUtcNow();
        var reaparrTimeZone = _settings.DateTimeSettings.TimeZone;
        ServerDownloadScheduleStatusDTO? inheritedStatus = null;
        var statuses = new Dictionary<string, ServerDownloadScheduleStatusDTO?>(servers.Count, StringComparer.Ordinal);

        foreach (var server in servers)
        {
            if (statuses.ContainsKey(server.MachineIdentifier))
                continue;

            if (customSchedules.GetValueOrDefault(server.MachineIdentifier) is { Enabled: true } customSchedule)
                statuses[server.MachineIdentifier] = Evaluate(
                    customSchedule,
                    reaparrTimeZone,
                    server.LocationTimeZone,
                    now
                );
            else if (globalSchedule.Enabled)
                statuses[server.MachineIdentifier] = inheritedStatus ??= Evaluate(
                    globalSchedule,
                    reaparrTimeZone,
                    null,
                    now
                );
        }

        return statuses;
    }

    /// <inheritdoc />
    public bool IsScheduleEnabled(string machineIdentifier) => GetEffectiveSchedule(machineIdentifier).Enabled;

    /// <inheritdoc />
    public async Task<bool> IsHeldAsync(int serverId)
    {
        using var db = await _dbContextFactory.CreateAsync();
        var server = await db
            .PlexServers.Where(x => x.Id == serverId)
            .Select(x => new
            {
                x.IsDownloadsPausedByUser,
                x.MachineIdentifier,
                x.LocationTimeZone,
            })
            .SingleOrDefaultAsync(CancellationToken.None);

        return server is null
            || server.IsDownloadsPausedByUser
            || IsPausedBySchedule(server.MachineIdentifier, server.LocationTimeZone);
    }

    /// <inheritdoc />
    public bool IsPausedBySchedule(string machineIdentifier, string? detectedTimeZone)
    {
        var schedule = GetEffectiveSchedule(machineIdentifier);
        return schedule.Enabled
            && GetCurrentPoint(schedule, _settings.DateTimeSettings.TimeZone, detectedTimeZone, _clock.GetUtcNow())
                == DownloadSchedule.Pause;
    }

    /// <inheritdoc />
    public (bool IsPaused, DateTimeOffset? NextChangeAt, bool IsCustom) GetQueueState(
        string machineIdentifier,
        string? detectedTimeZone
    )
    {
        var schedule = GetEffectiveSchedule(machineIdentifier);
        if (!schedule.Enabled)
            return default;

        if (!TryResolveSchedule(schedule, _settings.DateTimeSettings.TimeZone, detectedTimeZone, out var zone, out _))
            return (true, null, schedule is ServerDownloadSchedule);

        // Rate changes are handled by the speed-limit job, not by queue admission.
        if (!schedule.Days.Values.Any(day => day.ContainsValue(DownloadSchedule.Pause)))
            return default;

        var now = Instant.FromDateTimeOffset(_clock.GetUtcNow());
        var isPaused = EvaluatePointAt(schedule, now.InZone(zone!).LocalDateTime) == DownloadSchedule.Pause;
        var currentPoint = isPaused ? DownloadSchedule.Pause : (int?)null;
        return (
            isPaused,
            FindNextChange(schedule, zone!, now, currentPoint, pausesOnly: true),
            schedule is ServerDownloadSchedule
        );
    }

    #endregion

    #region Schedule Evaluation

    internal static int? GetCurrentPoint(
        DownloadSchedule schedule,
        string reaparrTimeZone,
        string? detectedTimeZone,
        DateTimeOffset now
    )
    {
        if (!schedule.Enabled)
            return null;

        if (!TryResolveSchedule(schedule, reaparrTimeZone, detectedTimeZone, out var zone, out _))
            return DownloadSchedule.Pause;

        return EvaluatePointAt(schedule, Instant.FromDateTimeOffset(now).InZone(zone!).LocalDateTime);
    }

    internal static ServerDownloadScheduleStatusDTO Evaluate(
        DownloadSchedule schedule,
        string reaparrTimeZone,
        string? detectedTimeZone,
        DateTimeOffset now
    )
    {
        var isCustom = schedule is ServerDownloadSchedule;
        if (!TryResolveSchedule(schedule, reaparrTimeZone, detectedTimeZone, out var zone, out var usesFallback))
            return new ServerDownloadScheduleStatusDTO(null, false, null, null, usesFallback, isCustom);

        var instant = Instant.FromDateTimeOffset(now);
        var point = EvaluatePointAt(schedule, instant.InZone(zone!).LocalDateTime);
        return new ServerDownloadScheduleStatusDTO(
            zone!.Id,
            point != DownloadSchedule.Pause,
            FindNextChange(schedule, zone, instant, point),
            point is > 0 ? point : null,
            usesFallback,
            isCustom
        );
    }

    #endregion

    #region Helpers

    private DownloadSchedule GetEffectiveSchedule(string machineIdentifier) =>
        _settings.ServerSettings.GetDownloadSchedule(machineIdentifier) is { Enabled: true } customSchedule
            ? customSchedule
            : _settings.DownloadManagerSettings.DownloadSchedule;

    private bool HasEnabledServerSchedule() =>
        _settings.ServerSettings.Data.Any(x => x.DownloadSchedule is { Enabled: true });

    // Match the first settings row for each machine, matching PlexServerSettingsModule.GetDownloadSchedule.
    private Dictionary<string, ServerDownloadSchedule?> BuildCustomScheduleLookup()
    {
        var rows = _settings.ServerSettings.Data;
        var schedules = new Dictionary<string, ServerDownloadSchedule?>(rows.Count, StringComparer.Ordinal);
        foreach (var row in rows)
            schedules.TryAdd(row.MachineIdentifier, row.DownloadSchedule);
        return schedules;
    }

    private static bool TryResolveSchedule(
        DownloadSchedule schedule,
        string reaparrTimeZone,
        string? detectedTimeZone,
        out DateTimeZone? zone,
        out bool usesFallbackTimeZone
    )
    {
        zone = ResolveZone(schedule, reaparrTimeZone, detectedTimeZone, out usesFallbackTimeZone);
        return zone is not null && DownloadSchedule.IsValidDays(schedule.Days);
    }

    private static DateTimeZone? ResolveZone(
        DownloadSchedule schedule,
        string reaparrTimeZone,
        string? detectedTimeZone,
        out bool usesFallbackTimeZone
    )
    {
        usesFallbackTimeZone = false;
        if (schedule is ServerDownloadSchedule { UseReaparrTime: false })
        {
            if (detectedTimeZone is not null && DateTimeZoneProviders.Tzdb.GetZoneOrNull(detectedTimeZone) is { } zone)
                return zone;

            usesFallbackTimeZone = true;
        }

        // The application setting also accepts platform time-zone IDs.
        return DateTimeZoneProviders.Tzdb.GetZoneOrNull(reaparrTimeZone)
            ?? (
                TimeZoneInfo.TryFindSystemTimeZoneById(reaparrTimeZone, out var info)
                    ? BclDateTimeZone.FromTimeZoneInfo(info)
                    : null
            );
    }

    private static int? EvaluatePointAt(DownloadSchedule schedule, LocalDateTime localTime) =>
        InspectDayAt(schedule, localTime, referencePoint: null, pausesOnly: false).CurrentPoint;

    private static (int? CurrentPoint, int NextCandidateMinute) InspectDayAt(
        DownloadSchedule schedule,
        LocalDateTime localTime,
        int? referencePoint,
        bool pausesOnly
    )
    {
        var nextCandidateMinute = MINUTES_PER_DAY;
        if (!schedule.Days.TryGetValue(Enum.GetName(localTime.DayOfWeek)!, out var changePoints))
            return (null, nextCandidateMinute);

        var currentMinuteOfDay = localTime.Hour * 60 + localTime.Minute;
        var latestChangeMinute = -1;
        int? activePoint = null;

        foreach (var (time, rawPoint) in changePoints)
        {
            var pointMinute = ParseMinuteOfDay(time);
            var effectivePoint = pausesOnly && rawPoint != DownloadSchedule.Pause ? null : rawPoint;

            if (pointMinute > currentMinuteOfDay)
            {
                if (effectivePoint != referencePoint)
                    nextCandidateMinute = Math.Min(nextCandidateMinute, pointMinute);
            }
            else if (pointMinute > latestChangeMinute)
            {
                latestChangeMinute = pointMinute;
                activePoint = effectivePoint;
            }
        }

        return (activePoint, nextCandidateMinute);
    }

    // DownloadSchedule.IsValidDays guarantees validated "HH:00" or "HH:30" half-hour keys.
    private static int ParseMinuteOfDay(string time)
    {
        var hours = (time[0] - '0') * 10 + (time[1] - '0');
        var minutes = (time[3] - '0') * 10;
        return hours * 60 + minutes;
    }

    private static DateTimeOffset? FindNextChange(
        DownloadSchedule schedule,
        DateTimeZone zone,
        Instant now,
        int? currentPoint,
        bool pausesOnly = false
    )
    {
        if (schedule.Days.Count == 0)
            return null;

        // Walk actual instants, stopping at offset transitions before the next point or midnight.
        // A skipped weekly slot may not occur until the following week. Repeated slots occur twice.
        var searchEnd = now.Plus(Duration.FromDays(MAX_SEARCH_DAYS));
        var cursor = now;

        while (cursor < searchEnd)
        {
            var localTime = cursor.InZone(zone).LocalDateTime;
            var (pointAtCursor, nextCandidateMinute) = InspectDayAt(schedule, localTime, currentPoint, pausesOnly);
            if (pointAtCursor != currentPoint)
                return cursor.ToDateTimeOffset();

            var interval = zone.GetZoneInterval(cursor);
            var nextLocalInstant = localTime
                .Date.AtMidnight()
                .PlusMinutes(nextCandidateMinute)
                .WithOffset(interval.WallOffset)
                .ToInstant();
            cursor = interval.HasEnd && interval.End < nextLocalInstant ? interval.End : nextLocalInstant;
        }

        return null;
    }

    #endregion
}
