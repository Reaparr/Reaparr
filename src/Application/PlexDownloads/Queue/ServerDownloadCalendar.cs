using NodaTime;

namespace Reaparr.Application;

/// <summary>
/// Validates and evaluates opt-in weekly Plex server download windows in the server's local wall-clock time.
/// </summary>
/// <remarks>
/// Windows use ISO weekdays (1 = Monday through 7 = Sunday). A window with an end earlier than its start
/// (or an end of <c>1440</c> for <c>24:00</c>) continues into the following day. During daylight-saving
/// transitions, wall-clock hours are authoritative: skipped times never open a window, while repeated
/// times can match the window more than once.
/// </remarks>
internal static class ServerDownloadCalendar
{
    private const int MinutesPerDay = 24 * 60;
    private const int DaysPerWeek = 7;
    private const int MinutesPerWeek = DaysPerWeek * MinutesPerDay;

    // Include a second occurrence if this week's only window falls entirely in a DST gap.
    private const int WeeksToSearch = 3;
    private const long TicksPerMinute = TimeSpan.TicksPerMinute;
    private const long TicksPerDay = TimeSpan.TicksPerDay;

    internal static PlexServerDTO ToServerDTO(
        this PlexServer server,
        IServerSettingsModule settings,
        TimeProvider clock
    )
    {
        var dto = server.ToDTO();
        dto.DownloadScheduleStatus = GetStatus(settings, clock, server.MachineIdentifier, server.LocationTimeZone);
        return dto;
    }

    internal static ServerDownloadScheduleStatusDTO? GetStatus(
        IServerSettingsModule settings,
        TimeProvider clock,
        string machineIdentifier,
        string? detectedTimeZone
    ) =>
        settings.GetDownloadSchedule(machineIdentifier) is { Enabled: true } schedule
            ? Evaluate(schedule, detectedTimeZone, clock.GetUtcNow())
            : null;

    internal static async Task<bool> IsHeldAsync(
        IReaparrDbContext db,
        IServerSettingsModule settings,
        TimeProvider clock,
        int serverId
    )
    {
        var server = await db
            .PlexServers.Where(x => x.Id == serverId)
            .Select(x => new
            {
                x.IsDownloadsPausedByUser,
                x.MachineIdentifier,
                x.LocationTimeZone,
            })
            .SingleOrDefaultAsync(CancellationToken.None);
        if (server is null || server.IsDownloadsPausedByUser)
            return true;
        if (settings.GetDownloadSchedule(server.MachineIdentifier) is not { Enabled: true } schedule)
            return false;

        // Dispatch only needs the current decision, not a search for the next transition.
        var zone = ResolveZone(schedule.TimeZone ?? server.LocationTimeZone);
        return zone is null
            || !IsValid(schedule)
            || !IsActive(
                Instant.FromDateTimeOffset(clock.GetUtcNow()).InZone(zone).LocalDateTime,
                BuildWeeklyIntervals(schedule.Windows)
            );
    }

    /// <summary>
    /// Returns whether a schedule is structurally valid. A <see langword="null"/> schedule is valid, and a
    /// disabled schedule may have no windows, but every present list must be non-null and every value valid.
    /// </summary>
    internal static bool IsValid(ServerDownloadSchedule? schedule)
    {
        if (schedule is null)
            return true;

        if (schedule.Windows is null)
            return false;

        if (schedule.TimeZone is not null && ResolveZone(schedule.TimeZone) is null)
            return false;

        foreach (var window in schedule.Windows)
        {
            if (window is null || window.Days is null || window.Days.Count == 0)
                return false;

            foreach (var day in window.Days)
            {
                if (day is < 1 or > 7)
                    return false;
            }

            if (window.FromMinute is < 0 or >= MinutesPerDay)
                return false;

            if (window.UntilMinute is < 0 or > MinutesPerDay)
                return false;

            if (window.FromMinute == window.UntilMinute)
                return false;
        }

        return !schedule.Enabled || schedule.Windows.Count > 0;
    }

    /// <summary>
    /// Evaluates the schedule at <paramref name="now"/>, returning <see langword="null"/> only when the schedule
    /// is absent or disabled. An active schedule without a usable time zone or with invalid data is denied.
    /// The returned instant, when present, is the next real state change (opening or closing) after <paramref name="now"/>.
    /// </summary>
    internal static ServerDownloadScheduleStatusDTO? Evaluate(
        ServerDownloadSchedule? schedule,
        string? detectedTimeZone,
        DateTimeOffset now
    )
    {
        if (schedule is null || !schedule.Enabled)
            return null;

        if (!IsValid(schedule))
            return new ServerDownloadScheduleStatusDTO(null, false, null);

        var zone = ResolveZone(schedule.TimeZone ?? detectedTimeZone);
        if (zone is null)
            return new ServerDownloadScheduleStatusDTO(null, false, null);

        var intervals = BuildWeeklyIntervals(schedule.Windows);
        if (IsAlwaysOpen(intervals))
            return new ServerDownloadScheduleStatusDTO(zone.Id, true, null);

        var nowInstant = Instant.FromDateTimeOffset(now);
        var localNow = nowInstant.InZone(zone).LocalDateTime;
        var isAllowed = IsActive(localNow, intervals);

        var candidates = CollectChangeCandidates(zone, localNow, intervals, nowInstant);
        foreach (var candidate in candidates)
        {
            if (candidate <= nowInstant)
                continue;

            var candidateIsAllowed = IsActive(candidate.InZone(zone).LocalDateTime, intervals);
            if (candidateIsAllowed != isAllowed)
                return new ServerDownloadScheduleStatusDTO(zone.Id, isAllowed, candidate.ToDateTimeOffset());
        }

        return new ServerDownloadScheduleStatusDTO(zone.Id, isAllowed, null);
    }

    private static DateTimeZone? ResolveZone(string? timeZone)
    {
        if (string.IsNullOrEmpty(timeZone))
            return null;

        return DateTimeZoneProviders.Tzdb.GetZoneOrNull(timeZone);
    }

    private static List<WeeklyInterval> BuildWeeklyIntervals(IReadOnlyList<ServerDownloadWindow> windows)
    {
        var raw = new List<WeeklyInterval>();
        foreach (var window in windows)
        {
            var duration =
                window.UntilMinute > window.FromMinute
                    ? window.UntilMinute - window.FromMinute
                    : window.UntilMinute + MinutesPerDay - window.FromMinute;

            foreach (var day in window.Days)
            {
                var start = (day - 1) * MinutesPerDay + window.FromMinute;
                var end = start + duration;
                if (end <= MinutesPerWeek)
                {
                    raw.Add(new WeeklyInterval(start, end));
                }
                else
                {
                    raw.Add(new WeeklyInterval(start, MinutesPerWeek));
                    raw.Add(new WeeklyInterval(0, end - MinutesPerWeek));
                }
            }
        }

        raw.Sort(
            static (left, right) =>
            {
                var startComparison = left.StartMinute.CompareTo(right.StartMinute);
                return startComparison != 0 ? startComparison : left.EndMinute.CompareTo(right.EndMinute);
            }
        );

        var merged = new List<WeeklyInterval>();
        foreach (var interval in raw)
        {
            if (merged.Count == 0 || interval.StartMinute > merged[^1].EndMinute)
            {
                merged.Add(interval);
                continue;
            }

            var current = merged[^1];
            if (interval.EndMinute > current.EndMinute)
                merged[^1] = new WeeklyInterval(current.StartMinute, interval.EndMinute);
        }

        return merged;
    }

    private static bool IsAlwaysOpen(List<WeeklyInterval> intervals) =>
        intervals.Count == 1 && intervals[0].StartMinute == 0 && intervals[0].EndMinute == MinutesPerWeek;

    private static bool IsActive(LocalDateTime localDateTime, List<WeeklyInterval> intervals)
    {
        var tickOfWeek = ((int)localDateTime.Date.DayOfWeek - 1) * TicksPerDay + localDateTime.TimeOfDay.TickOfDay;
        foreach (var interval in intervals)
        {
            if (tickOfWeek >= interval.StartMinute * TicksPerMinute && tickOfWeek < interval.EndMinute * TicksPerMinute)
                return true;
        }

        return false;
    }

    private static SortedSet<Instant> CollectChangeCandidates(
        DateTimeZone zone,
        LocalDateTime localNow,
        List<WeeklyInterval> intervals,
        Instant nowInstant
    )
    {
        var candidates = new SortedSet<Instant>();
        var boundaryMinutes = new HashSet<int>();
        foreach (var interval in intervals)
        {
            boundaryMinutes.Add(interval.StartMinute % MinutesPerWeek);
            boundaryMinutes.Add(interval.EndMinute % MinutesPerWeek);
        }

        var weekStart = localNow.Date.PlusDays(1 - (int)localNow.Date.DayOfWeek);
        for (var week = 0; week < WeeksToSearch; week++)
        {
            foreach (var boundaryMinute in boundaryMinutes)
            {
                var localDateTime = weekStart
                    .PlusDays(week * DaysPerWeek + boundaryMinute / MinutesPerDay)
                    .At(new LocalTime(boundaryMinute % MinutesPerDay / 60, boundaryMinute % 60));
                var mapping = zone.MapLocal(localDateTime);
                if (mapping.Count >= 1)
                    candidates.Add(mapping.First().ToInstant());
                if (mapping.Count == 2)
                    candidates.Add(mapping.Last().ToInstant());
            }
        }

        // Transitions are needed both for skipped wall-clock times and for wall-clock jumps into or out of a window.
        var horizonEnd = nowInstant.Plus(Duration.FromDays(WeeksToSearch * DaysPerWeek + 1));
        foreach (var zoneInterval in zone.GetZoneIntervals(nowInstant, horizonEnd).Skip(1))
            candidates.Add(zoneInterval.Start);

        return candidates;
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
    private readonly record struct WeeklyInterval(int StartMinute, int EndMinute);
}
