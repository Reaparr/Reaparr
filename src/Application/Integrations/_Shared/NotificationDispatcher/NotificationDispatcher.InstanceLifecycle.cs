using Microsoft.Extensions.Logging;

namespace Reaparr.Application;

public sealed partial class NotificationDispatcher
{
    public bool TrackInstanceReady() =>
        TryPublish(NotificationEvent.InstanceReady, new { _instance.InstanceRunId, _instance.Version });

    public bool TrackInstanceShutdownStarted(bool fatal) =>
        TryPublish(
            NotificationEvent.InstanceShutdownStarted,
            new
            {
                _instance.InstanceRunId,
                _instance.Version,
                Reason = fatal ? ShutdownReason.FatalError : ShutdownReason.HostStopping,
            },
            severity: fatal ? LogLevel.Critical : null
        );

    [JsonConverter(typeof(JsonStringEnumConverter<ShutdownReason>))]
    private enum ShutdownReason
    {
        [JsonStringEnumMemberName("host_stopping")]
        HostStopping,

        [JsonStringEnumMemberName("fatal_error")]
        FatalError,
    }
}
