namespace Reaparr.Application;

public sealed partial class NotificationDispatcher
{
    public Task<bool> TrackLibrarySyncStartedAsync(int plexLibraryId) =>
        TrackLibrarySyncAsync(NotificationEvent.LibrarySyncStarted, plexLibraryId);

    public Task<bool> TrackLibrarySyncCompletedAsync(int plexLibraryId) =>
        TrackLibrarySyncAsync(NotificationEvent.LibrarySyncCompleted, plexLibraryId);

    public Task<bool> TrackLibrarySyncFailedAsync(int plexLibraryId) =>
        TrackLibrarySyncAsync(NotificationEvent.LibrarySyncFailed, plexLibraryId);

    public async Task<bool> TrackLibrarySyncUpdateAsync(
        int plexLibraryId,
        int received,
        int? total,
        decimal? percentage,
        string timeRemaining,
        bool isComplete,
        (
            PlexMediaType MediaType,
            int Received,
            int? Total,
            decimal? Percentage,
            string TimeRemaining,
            bool IsComplete
        )[] items
    )
    {
        var data = await LoadLibraryIdentityAsync(plexLibraryId);
        if (data is not { } syncData)
            return false;
        return TryPublish(
            NotificationEvent.LibrarySyncUpdate,
            new
            {
                syncData.PlexServerId,
                syncData.PlexServerDisplayName,
                syncData.PlexLibraryId,
                syncData.PlexLibraryDisplayName,
                PlexLibraryType = syncData.PlexLibraryType.ToString(),
                Received = received,
                Total = total,
                Percentage = percentage,
                TimeRemaining = timeRemaining,
                IsComplete = isComplete,
                Items = items
                    .Select(x => new
                    {
                        MediaType = x.MediaType.ToString(),
                        x.Received,
                        x.Total,
                        x.Percentage,
                        x.TimeRemaining,
                        x.IsComplete,
                    })
                    .ToArray(),
            }
        );
    }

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
