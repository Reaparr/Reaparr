namespace Reaparr.Application;

public partial interface INotificationIntegration
{
    bool TrackInstanceReady();

    bool TrackInstanceShutdownStarted(bool fatal);
}
