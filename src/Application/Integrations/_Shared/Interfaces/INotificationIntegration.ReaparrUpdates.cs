namespace Reaparr.Application;

public partial interface INotificationIntegration
{
    bool TrackReaparrUpdateAvailable(string availableVersion, IReadOnlyList<string> releaseUrls);
}
