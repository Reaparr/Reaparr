namespace Reaparr.Application.Contracts;

public interface IDownloadSpeedLimitProvider
{
    /// <summary>
    /// Gets the current scheduled allocation for a server.
    /// </summary>
    /// <param name="machineIdentifier">The Plex server machine identifier.</param>
    /// <returns>The effective limit in bytes per second, or zero for Unlimited.</returns>
    long GetEffectiveDownloadSpeedLimit(string machineIdentifier);

    /// <summary>
    /// Observes changes to a server's scheduled allocation.
    /// </summary>
    /// <param name="machineIdentifier">The Plex server machine identifier.</param>
    /// <returns>Distinct limits in bytes per second, with zero representing Unlimited.</returns>
    IObservable<long> GetEffectiveDownloadSpeedLimitObservable(string machineIdentifier);
}
