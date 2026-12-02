namespace Reaparr.Application;

public sealed partial class NotificationDispatcher
{
    private readonly Lock _librarySyncUpdateGate = new();
    private readonly Dictionary<
        int,
        (long Timestamp, IReadOnlyList<LibraryProgressItem> Items)
    > _lastLibrarySyncUpdate = new();

    public Task<bool> TrackLibrarySyncStartedAsync(int plexLibraryId)
    {
        lock (_librarySyncUpdateGate)
            _lastLibrarySyncUpdate.Remove(plexLibraryId);
        return TrackLibrarySyncAsync(NotificationEvent.LibrarySyncStarted, plexLibraryId);
    }

    public Task<bool> TrackLibrarySyncCompletedAsync(int plexLibraryId) =>
        TrackLibrarySyncTerminalAsync(NotificationEvent.LibrarySyncCompleted, plexLibraryId);

    public Task<bool> TrackLibrarySyncFailedAsync(int plexLibraryId) =>
        TrackLibrarySyncTerminalAsync(NotificationEvent.LibrarySyncFailed, plexLibraryId);

    private Task<bool> TrackLibrarySyncTerminalAsync(NotificationEvent eventType, int plexLibraryId)
    {
        lock (_librarySyncUpdateGate)
            _lastLibrarySyncUpdate.Remove(plexLibraryId);
        return TrackLibrarySyncAsync(eventType, plexLibraryId);
    }

    public async Task<bool> TrackLibrarySyncUpdateAsync(LibraryProgress progress)
    {
        var now = _clock.GetTimestamp();
        lock (_librarySyncUpdateGate)
        {
            if (
                _lastLibrarySyncUpdate.TryGetValue(progress.PlexLibraryId, out var previous)
                && (
                    _clock.GetElapsedTime(previous.Timestamp, now) < TimeSpan.FromSeconds(1)
                    || (
                        previous.Items.Count == progress.Items.Count
                        && previous
                            .Items.Zip(progress.Items)
                            .All(pair =>
                                pair.First.MediaType == pair.Second.MediaType
                                && pair.First.Received == pair.Second.Received
                                && pair.First.Total == pair.Second.Total
                            )
                    )
                )
            )
                return false;
            _lastLibrarySyncUpdate[progress.PlexLibraryId] = (now, progress.Items);
        }

        var data = await LoadLibraryIdentityAsync(progress.PlexLibraryId);
        if (data is not { } syncData)
            return false;
        var hasUnknownTotals = progress.Items.Any(x => x.Total < 0);
        return TryPublish(
            NotificationEvent.LibrarySyncUpdate,
            new
            {
                syncData.PlexServerId,
                syncData.PlexServerDisplayName,
                syncData.PlexLibraryId,
                syncData.PlexLibraryDisplayName,
                PlexLibraryType = syncData.PlexLibraryType.ToString(),
                progress.Received,
                Total = hasUnknownTotals ? (int?)null : progress.Total,
                Percentage = hasUnknownTotals ? (decimal?)null : progress.Percentage,
                TimeRemaining = hasUnknownTotals ? (TimeSpan?)null : progress.TimeRemaining,
                progress.IsComplete,
                Items = progress
                    .Items.Select(item => new
                    {
                        item.MediaType,
                        item.Received,
                        Total = item.Total < 0 ? (int?)null : item.Total,
                        Percentage = item.Total < 0 ? (decimal?)null : item.Percentage,
                        TimeRemaining = item.Total < 0 ? (TimeSpan?)null : item.TimeRemaining,
                        item.IsComplete,
                    })
                    .ToArray(),
            }
        );
    }

    public bool TrackLibraryMediaChanged(CrudMoviesReport report) =>
        TryPublish(NotificationEvent.LibraryMediaChanged, report);

    public bool TrackLibraryMediaChanged(BulkInsertTvShowsRapport report) =>
        TryPublish(NotificationEvent.LibraryMediaChanged, report);

    public bool TrackLibraryMediaChanged(CrudMusicReport report) =>
        TryPublish(NotificationEvent.LibraryMediaChanged, report);

    public bool TrackLibraryMediaChanged(CrudPhotosReport report) =>
        TryPublish(NotificationEvent.LibraryMediaChanged, report);

    public bool TrackLibraryMediaChanged(CrudOtherVideosReport report) =>
        TryPublish(NotificationEvent.LibraryMediaChanged, report);

    private async Task<bool> TrackLibrarySyncAsync(NotificationEvent eventType, int plexLibraryId)
    {
        var data = await LoadLibraryIdentityAsync(plexLibraryId);
        if (data is not { } syncData)
            return false;
        return TryPublish(
            eventType,
            new
            {
                syncData.PlexServerId,
                syncData.PlexServerDisplayName,
                syncData.PlexLibraryId,
                syncData.PlexLibraryDisplayName,
                PlexLibraryType = syncData.PlexLibraryType.ToString(),
                Reason = eventType == NotificationEvent.LibrarySyncFailed ? "operation_failed" : null,
            }
        );
    }

    private async Task<(
        int PlexServerId,
        string? PlexServerDisplayName,
        int PlexLibraryId,
        string? PlexLibraryDisplayName,
        PlexMediaType PlexLibraryType
    )?> LoadLibraryIdentityAsync(int plexLibraryId)
    {
        var result = await Result.Try(
            async Task<(
                int PlexServerId,
                string? PlexServerDisplayName,
                int PlexLibraryId,
                string? PlexLibraryDisplayName,
                PlexMediaType PlexLibraryType
            )?> () =>
            {
                using var db = await _dbContextFactory.CreateAsync();
                var library = await db
                    .PlexLibraries.IgnoreIsEnabledFilter()
                    .Where(x => x.Id == plexLibraryId)
                    .Select(x => new
                    {
                        x.Id,
                        x.PlexServerId,
                        PlexServerDisplayName = x.PlexServer!.Name,
                        PlexLibraryDisplayName = x.Title,
                        x.Type,
                    })
                    .SingleOrDefaultAsync(CancellationToken.None);
                return library is null
                    ? null
                    : (
                        library.PlexServerId,
                        library.PlexServerDisplayName,
                        library.Id,
                        library.PlexLibraryDisplayName,
                        library.Type
                    );
            }
        );
        if (result.IsFailed)
        {
            result.LogIfFailed();
            return null;
        }
        return result.Value;
    }
}
