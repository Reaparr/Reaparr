namespace Reaparr.Application;

public sealed partial class NotificationDispatcher
{
    public Task<bool> TrackPlexAccountCredentialsRejectedAsync(int accountId) =>
        TrackPlexAccountHealthAsync(NotificationEvent.PlexAccountCredentialsRejected, accountId);

    public Task<bool> TrackPlexAccountCredentialsRestoredAsync(int accountId) =>
        TrackPlexAccountHealthAsync(NotificationEvent.PlexAccountCredentialsRestored, accountId);

    private async Task<bool> TrackPlexAccountHealthAsync(NotificationEvent eventType, int accountId)
    {
        var result = await Result.Try(async Task<string?> () =>
        {
            using var db = await _dbContextFactory.CreateAsync();
            return await db
                .PlexAccounts.Where(x => x.Id == accountId)
                .Select(x => x.DisplayName)
                .SingleOrDefaultAsync(CancellationToken.None);
        });
        if (result.IsFailed)
        {
            result.LogIfFailed();
            return false;
        }
        return result.Value is { } name
            && TryPublish(eventType, new { AccountId = accountId, AccountDisplayName = name });
    }
}
