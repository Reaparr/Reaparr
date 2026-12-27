using System.Reactive.Linq;
using System.Reactive.Subjects;

namespace Reaparr.Application;

public sealed class DownloadSpeedLimitProvider : IDownloadSpeedLimitProvider
{
    private readonly BehaviorSubject<IReadOnlyDictionary<string, long>> _scheduledLimits = new(
        new Dictionary<string, long>()
    );

    /// <inheritdoc />
    public void SetScheduledDownloadSpeedLimits(IReadOnlyDictionary<string, long> limits)
    {
        foreach (var limit in limits.Values)
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit, nameof(limits));

        _scheduledLimits.OnNext(new Dictionary<string, long>(limits, StringComparer.Ordinal));
    }

    /// <inheritdoc />
    public long GetEffectiveDownloadSpeedLimit(string machineIdentifier) =>
        _scheduledLimits.Value.GetValueOrDefault(machineIdentifier);

    /// <inheritdoc />
    public IObservable<long> GetEffectiveDownloadSpeedLimitObservable(string machineIdentifier) =>
        _scheduledLimits.Select(limits => limits.GetValueOrDefault(machineIdentifier)).DistinctUntilChanged();

    /// <inheritdoc />
    public void Dispose() => _scheduledLimits.Dispose();
}
