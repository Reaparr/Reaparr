using Microsoft.Extensions.Logging;

namespace Reaparr.Application;

internal sealed record NotificationEventDefinition(
    string Category,
    string Title,
    LogLevel Severity,
    bool IsSuccess = false
)
{
    private const LogLevel Info = LogLevel.Information;
    private const LogLevel Warn = LogLevel.Warning;
    private const LogLevel Error = LogLevel.Error;

    internal static IReadOnlyDictionary<NotificationEvent, NotificationEventDefinition> ByEvent { get; } =
        new Dictionary<NotificationEvent, NotificationEventDefinition>
        {
            [NotificationEvent.DownloadStarted] = new("Downloads", "Download started", Info),
            [NotificationEvent.DownloadPaused] = new("Downloads", "Download automatically paused", Info),
            [NotificationEvent.DownloadResumed] = new("Downloads", "Download automatically resumed", Info),
            [NotificationEvent.DownloadCompleted] = new("Downloads", "Download completed", Info, IsSuccess: true),
            [NotificationEvent.DownloadFailed] = new("Downloads", "Download failed", Error),
            [NotificationEvent.LibrarySyncStarted] = new("Plex Library", "Library sync started", Info),
            [NotificationEvent.LibrarySyncUpdate] = new("Plex Library", "Library sync progress", Info),
            [NotificationEvent.LibrarySyncCompleted] = new(
                "Plex Library",
                "Library sync completed",
                Info,
                IsSuccess: true
            ),
            [NotificationEvent.LibrarySyncFailed] = new("Plex Library", "Library sync failed", Error),
            [NotificationEvent.PlexAccessServerGranted] = new(
                "Plex Server",
                "Plex server access granted",
                Info,
                IsSuccess: true
            ),
            [NotificationEvent.PlexAccessServerRevoked] = new("Plex Server", "Plex server access revoked", Warn),
            [NotificationEvent.PlexAccessLibraryGranted] = new(
                "Plex Library",
                "Plex library access granted",
                Info,
                IsSuccess: true
            ),
            [NotificationEvent.PlexAccessLibraryRevoked] = new("Plex Library", "Plex library access revoked", Warn),
            [NotificationEvent.PlexConnectivityServerOffline] = new(
                "Plex Server",
                "Plex server unreachable",
                Warn
            ),
            [NotificationEvent.PlexConnectivityServerOnline] = new(
                "Plex Server",
                "Plex server reachable again",
                Info,
                IsSuccess: true
            ),
            [NotificationEvent.PlexAccountCredentialsRejected] = new(
                "Plex Account",
                "Plex credentials rejected",
                Error
            ),
            [NotificationEvent.LibraryMediaChanged] = new("Plex Library", "Library media changed", Info),
            [NotificationEvent.ReaparrUpdateAvailable] = new("Reaparr", "Reaparr update available", Info),
            [NotificationEvent.SonarrUnreachable] = new("Integrations", "Sonarr unreachable", Warn),
            [NotificationEvent.SonarrReachable] = new("Integrations", "Sonarr reachable again", Info, IsSuccess: true),
            [NotificationEvent.SonarrCredentialsRejected] = new("Integrations", "Sonarr credentials rejected", Error),
            [NotificationEvent.SonarrCredentialsRestored] = new(
                "Integrations",
                "Sonarr credentials working again",
                Info,
                IsSuccess: true
            ),
            [NotificationEvent.RadarrUnreachable] = new("Integrations", "Radarr unreachable", Warn),
            [NotificationEvent.RadarrReachable] = new("Integrations", "Radarr reachable again", Info, IsSuccess: true),
            [NotificationEvent.RadarrCredentialsRejected] = new("Integrations", "Radarr credentials rejected", Error),
            [NotificationEvent.RadarrCredentialsRestored] = new(
                "Integrations",
                "Radarr credentials working again",
                Info,
                IsSuccess: true
            ),
            [NotificationEvent.StorageDestinationMissing] = new(
                "Storage",
                "Destination directory not found",
                Warn
            ),
            [NotificationEvent.StorageDestinationFound] = new(
                "Storage",
                "Destination directory found",
                Info,
                IsSuccess: true
            ),
            [NotificationEvent.StorageSpaceLow] = new("Storage", "Destination storage running low", Warn),
            [NotificationEvent.PlexServerDiscovered] = new("Plex Server", "Plex server discovered", Info),
            [NotificationEvent.PlexLibraryDiscovered] = new("Plex Library", "Plex library discovered", Info),
            [NotificationEvent.InstanceReady] = new("Reaparr", "Reaparr ready", Info, IsSuccess: true),
            [NotificationEvent.InstanceShutdownStarted] = new("Reaparr", "Reaparr shutting down", Info),
        };
}
