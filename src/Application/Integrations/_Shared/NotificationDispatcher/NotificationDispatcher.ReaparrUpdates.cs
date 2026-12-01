namespace Reaparr.Application;

public sealed partial class NotificationDispatcher
{
    public bool TrackReaparrUpdateAvailable(AppUpdateCheckResult checkResult)
    {
        var releaseUrls = checkResult.ReleaseNotes
            .Select(x => x.ReleaseUrl)
            .Where(x => Uri.TryCreate(x, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
            .Distinct()
            .ToList();

        return TryPublish(
            NotificationEvent.ReaparrUpdateAvailable,
            new
            {
                CurrentVersion = checkResult.CurrentVersion,
                AvailableVersion = checkResult.NewestVersion,
                ReleaseUrls = releaseUrls,
            }
        );
    }
}
