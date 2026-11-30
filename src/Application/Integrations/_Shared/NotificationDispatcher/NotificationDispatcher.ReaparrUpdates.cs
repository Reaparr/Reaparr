namespace Reaparr.Application;

public sealed partial class NotificationDispatcher
{
    public bool TrackReaparrUpdateAvailable(string availableVersion, IReadOnlyList<string> releaseUrls) =>
        TryPublish(
            NotificationEvent.ReaparrUpdateAvailable,
            new
            {
                CurrentVersion = _instance.InformationalVersion,
                AvailableVersion = availableVersion,
                ReleaseUrls = releaseUrls,
            }
        );
}
