namespace Reaparr.Application.Contracts;

/// <summary>
/// Evaluates global and per-server download schedules for status reporting, queue admission,
/// and scheduled speed-limit allocation.
/// </summary>
public interface IServerDownloadCalendar
{
    /// <summary>
    /// Gets the current download schedule status for a server, or <see langword="null"/> when no enabled schedule applies.
    /// </summary>
    /// <param name="machineIdentifier">The Plex server machine identifier.</param>
    /// <param name="detectedTimeZone">The server's detected IANA time-zone identifier, if known.</param>
    /// <returns>
    /// The evaluated schedule status for the server, or <see langword="null"/> when both the server override
    /// and the global schedule are disabled.
    /// </returns>
    ServerDownloadScheduleStatusDTO? GetStatus(string machineIdentifier, string? detectedTimeZone);

    /// <summary>
    /// Evaluates the current download schedule status for each server at a single clock instant,
    /// reusing the global schedule evaluation across servers that inherit it.
    /// </summary>
    /// <param name="servers">The Plex servers to evaluate.</param>
    /// <returns>
    /// A dictionary keyed by server machine identifier containing each server's schedule status,
    /// or an empty dictionary when no schedules are enabled.
    /// </returns>
    IReadOnlyDictionary<string, ServerDownloadScheduleStatusDTO?> GetStatuses(IReadOnlyCollection<PlexServer> servers);

    /// <summary>
    /// Determines whether an enabled per-server or global download schedule currently applies to the server.
    /// </summary>
    /// <param name="machineIdentifier">The Plex server machine identifier.</param>
    /// <returns>
    /// <see langword="true"/> when either the server's custom schedule or the global schedule is enabled;
    /// otherwise <see langword="false"/>.
    /// </returns>
    bool IsScheduleEnabled(string machineIdentifier);

    /// <summary>
    /// Determines whether downloads for a server are currently held because the server is missing,
    /// manually paused by the user, or paused by its active schedule.
    /// </summary>
    /// <param name="serverId">The database identifier of the Plex server.</param>
    /// <returns>
    /// <see langword="true"/> when downloads must not start or continue for the server; otherwise <see langword="false"/>.
    /// </returns>
    Task<bool> IsHeldAsync(int serverId);

    /// <summary>
    /// Determines whether the server's active download schedule is currently in a pause interval
    /// (or fails closed due to an invalid schedule or unusable time zone).
    /// </summary>
    /// <param name="machineIdentifier">The Plex server machine identifier.</param>
    /// <param name="detectedTimeZone">The server's detected IANA time-zone identifier, if known.</param>
    /// <returns>
    /// <see langword="true"/> when the active schedule currently pauses downloads; otherwise <see langword="false"/>.
    /// </returns>
    bool IsPausedBySchedule(string machineIdentifier, string? detectedTimeZone);

    /// <summary>
    /// Returns whether the server is currently paused by its schedule and the next pause or resume
    /// transition time for queue wake-up scheduling.
    /// </summary>
    /// <param name="machineIdentifier">The Plex server machine identifier.</param>
    /// <param name="detectedTimeZone">The server's detected IANA time-zone identifier, if known.</param>
    /// <returns>
    /// A tuple of <c>IsPaused</c> and <c>NextChangeAt</c> tracking pause and resume transitions only
    /// (ignoring speed-limit changes). Returns <c>(true, null)</c> when an enabled schedule is invalid
    /// or lacks a usable time zone.
    /// </returns>
    (bool IsPaused, DateTimeOffset? NextChangeAt) GetQueueState(string machineIdentifier, string? detectedTimeZone);

    /// <summary>
    /// Recalculates and publishes scheduled download speed-limit allocations across currently downloading servers.
    /// </summary>
    /// <param name="localTime">
    /// Optional local-time override for deterministic tests; pass <see langword="null"/> to evaluate the
    /// current wall clock in the configured time zone.
    /// </param>
    /// <param name="cancellationToken">
    /// Token used to cancel waiting for the allocation gate or querying active downloads.
    /// </param>
    /// <returns>
    /// A <see cref="Result"/> indicating whether recalculation succeeded, failed validation or execution,
    /// or was cancelled.
    /// </returns>
    Task<Result> UpdateScheduledLimitsAsync(
        DateTimeOffset? localTime = null,
        CancellationToken cancellationToken = default
    );
}
