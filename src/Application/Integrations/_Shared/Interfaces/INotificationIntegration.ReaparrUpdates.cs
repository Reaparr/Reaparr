namespace Reaparr.Application;

public partial interface INotificationIntegration
{
    bool TrackReaparrUpdateAvailable(AppUpdateCheckResult checkResult);
}
