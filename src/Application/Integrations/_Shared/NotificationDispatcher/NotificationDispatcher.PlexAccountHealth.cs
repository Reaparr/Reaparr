namespace Reaparr.Application;

public sealed partial class NotificationDispatcher
{
    public async Task<bool> TrackPlexAccountCredentialsRejectedAsync(int accountId)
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
            && TryPublish(
                NotificationEvent.PlexAccountCredentialsRejected,
                new { AccountId = accountId, AccountDisplayName = name }
            );
    }
}
