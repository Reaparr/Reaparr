namespace Reaparr.Application;

public sealed partial class NotificationDispatcher
{
    // Only the router owns this map. Only the destination's serial send lane writes its receipt.
    private Dictionary<NotificationDestination, UpdateReceipt> _updateReceipts = [];

    private sealed record UpdateNotice(string CurrentVersion, string AvailableVersion)
    {
        [JsonPropertyName("releaseUrls")]
        public required IReadOnlyList<string> ReleaseUrls { get; init; }
    }

    private sealed class UpdateReceipt
    {
        public UpdateNotice? Delivered { get; set; }
    }

    public bool TrackReaparrUpdateAvailable(AppUpdateCheckResult checkResult)
    {
        var releaseUrls = checkResult
            .ReleaseNotes.Select(x => x.ReleaseUrl)
            .Where(x => Uri.TryCreate(x, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
            .Distinct()
            .ToList();

        return TryPublish(
            NotificationEvent.ReaparrUpdateAvailable,
            new UpdateNotice(checkResult.CurrentVersion, checkResult.NewestVersion) { ReleaseUrls = releaseUrls }
        );
    }
}
