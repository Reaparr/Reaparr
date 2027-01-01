using Serilog.Events;

namespace Reaparr.Application;

internal sealed class MediaOverviewTiming : IDisposable
{
    private readonly ILogger _log;
    private readonly MediaQueryFilter? _filter;
    private readonly Activity? _activity;
    private readonly IReadOnlyCollection<PlexMediaType>? _mediaTypes;
    private readonly TimeSpan _leaseWait;
    private readonly long _started;
    private long _phaseStart;
    private PlexMediaType _mediaType;
    private (string Phase, PlexMediaType MediaType, TimeSpan Duration) _slowest = ("None", default, default);
    private long _rowCount;

    private MediaOverviewTiming(ILogger log)
    {
        _log = log;
        _started = Stopwatch.GetTimestamp();
        _phaseStart = _started;
    }

    public MediaOverviewTiming(ILogger log, MediaQueryFilter filter)
        : this(log)
    {
        _filter = filter;
        _activity = Activity.Current;
    }

    public MediaOverviewTiming(ILogger log, IReadOnlyCollection<PlexMediaType> mediaTypes, TimeSpan leaseWait)
        : this(log)
    {
        _mediaTypes = mediaTypes;
        _leaseWait = leaseWait;
    }

    public void RecordSnapshotPath(string path, string? fallbackReason = null)
    {
        _activity?.SetTag(TelemetryProperty.Libraries.SnapshotPath, path);
        _activity?.SetTag(TelemetryProperty.Libraries.FallbackReason, fallbackReason);
    }

    public void StartRebuild(PlexMediaType mediaType)
    {
        _mediaType = mediaType;
        _phaseStart = Stopwatch.GetTimestamp();
    }

    public void RecordPhase(string phase, int? rows = null)
    {
        var now = Stopwatch.GetTimestamp();
        var elapsed = Stopwatch.GetElapsedTime(_phaseStart, now);
        _phaseStart = now;
        _rowCount += rows ?? 0;
        if (elapsed > _slowest.Duration)
            _slowest = (phase, _mediaType, elapsed);
    }

    internal static LogEventLevel QueryLevel(TimeSpan elapsed, TimeSpan slowestPhase) =>
        elapsed.TotalMilliseconds switch
        {
            >= 1000 => LogEventLevel.Warning,
            >= 250 => LogEventLevel.Debug,
            _ when slowestPhase.TotalMilliseconds >= 200 => LogEventLevel.Debug,
            _ => LogEventLevel.Verbose,
        };

    internal static LogEventLevel RebuildLevel(TimeSpan elapsed) =>
        elapsed.TotalSeconds switch
        {
            >= 10 => LogEventLevel.Warning,
            >= 2 => LogEventLevel.Debug,
            _ => LogEventLevel.Verbose,
        };

    public void Dispose()
    {
        var elapsed = Stopwatch.GetElapsedTime(_started);
        if (_filter is not null && _activity is { } activity)
        {
            activity.SetTag(TelemetryProperty.Libraries.QueryDurationMs, elapsed.TotalMilliseconds);
            activity.SetTag(TelemetryProperty.MediaType, _filter.MediaType.ToString());
            activity.SetTag(TelemetryProperty.HasQuery, _filter.SearchTerms.Any(term => term.Length >= 2));
        }
        var level = _filter is null ? RebuildLevel(elapsed + _leaseWait) : QueryLevel(elapsed, _slowest.Duration);
        if (!_log.IsEnabled(level))
            return;

        if (_filter is null)
        {
            _log.Here()
                .Write(
                    level,
                    "Media overview rebuild for {MediaTypes}: waited {LeaseWaitMs} ms for lease; {RowCount} input rows; slowest phase {SlowestPhase} for {SlowestMediaType} in {SlowestPhaseMs} ms; rebuild {DurationMs} ms",
                    _mediaTypes,
                    _leaseWait.TotalMilliseconds,
                    _rowCount,
                    _slowest.Phase,
                    _slowest.MediaType,
                    _slowest.Duration.TotalMilliseconds,
                    elapsed.TotalMilliseconds
                );
            return;
        }

        _log.Here()
            .Write(
                level,
                "Media overview query for {MediaType}: page {Page}, page size {PageSize}, sort {Sort}, {RowCount} rows; slowest phase {SlowestPhase} in {SlowestPhaseMs} ms; total {DurationMs} ms",
                _filter.MediaType,
                _filter.Page,
                _filter.PageSize,
                _filter.Parameters.Sort,
                _rowCount,
                _slowest.Phase,
                _slowest.Duration.TotalMilliseconds,
                elapsed.TotalMilliseconds
            );
    }
}
