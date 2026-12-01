using Microsoft.Extensions.Logging;

namespace Reaparr.Application;

internal sealed record NotificationEventDefinition(
    string Category,
    string Title,
    LogLevel Severity,
    bool IsSuccess = false
)
{
    private const LogLevel INFO = LogLevel.Information;
    private const LogLevel WARN = LogLevel.Warning;
    private const LogLevel ERROR = LogLevel.Error;

    internal static IReadOnlyDictionary<NotificationEvent, NotificationEventDefinition> ByEvent { get; } =
        new Dictionary<NotificationEvent, NotificationEventDefinition>
        {
            [NotificationEvent.DownloadStarted] = new("Downloads", "Download started", INFO),
            [NotificationEvent.DownloadPaused] = new("Downloads", "Download automatically paused", INFO),
            [NotificationEvent.DownloadResumed] = new("Downloads", "Download automatically resumed", INFO),
            [NotificationEvent.DownloadCompleted] = new("Downloads", "Download completed", INFO, IsSuccess: true),
            [NotificationEvent.DownloadFailed] = new("Downloads", "Download failed", ERROR),
            [NotificationEvent.LibrarySyncStarted] = new("Plex Library", "Library sync started", INFO),
            [NotificationEvent.LibrarySyncUpdate] = new("Plex Library", "Library sync progress", INFO),
            [NotificationEvent.LibrarySyncCompleted] = new(
                "Plex Library",
                "Library sync completed",
                INFO,
                IsSuccess: true
            ),
            [NotificationEvent.LibrarySyncFailed] = new("Plex Library", "Library sync failed", ERROR),
            [NotificationEvent.PlexAccessServerGranted] = new(
                "Plex Server",
                "Plex server access granted",
                INFO,
                IsSuccess: true
            ),
            [NotificationEvent.PlexAccessServerRevoked] = new("Plex Server", "Plex server access revoked", WARN),
            [NotificationEvent.PlexAccessLibraryGranted] = new(
                "Plex Library",
                "Plex library access granted",
                INFO,
                IsSuccess: true
            ),
            [NotificationEvent.PlexAccessLibraryRevoked] = new("Plex Library", "Plex library access revoked", WARN),
            [NotificationEvent.PlexConnectivityServerOffline] = new("Plex Server", "Plex server unreachable", WARN),
            [NotificationEvent.PlexConnectivityServerOnline] = new(
                "Plex Server",
                "Plex server reachable again",
                INFO,
                IsSuccess: true
            ),
            [NotificationEvent.PlexAccountCredentialsRejected] = new(
                "Plex Account",
                "Plex credentials rejected",
                ERROR
            ),
            [NotificationEvent.LibraryMediaChanged] = new("Plex Library", "Library media changed", INFO),
            [NotificationEvent.ReaparrUpdateAvailable] = new("Reaparr", "Reaparr update available", INFO),
            [NotificationEvent.SonarrUnreachable] = new("Integrations", "Sonarr unreachable", WARN),
            [NotificationEvent.SonarrReachable] = new("Integrations", "Sonarr reachable again", INFO, IsSuccess: true),
            [NotificationEvent.SonarrCredentialsRejected] = new("Integrations", "Sonarr credentials rejected", ERROR),
            [NotificationEvent.SonarrCredentialsRestored] = new(
                "Integrations",
                "Sonarr credentials working again",
                INFO,
                IsSuccess: true
            ),
            [NotificationEvent.RadarrUnreachable] = new("Integrations", "Radarr unreachable", WARN),
            [NotificationEvent.RadarrReachable] = new("Integrations", "Radarr reachable again", INFO, IsSuccess: true),
            [NotificationEvent.RadarrCredentialsRejected] = new("Integrations", "Radarr credentials rejected", ERROR),
            [NotificationEvent.RadarrCredentialsRestored] = new(
                "Integrations",
                "Radarr credentials working again",
                INFO,
                IsSuccess: true
            ),
            [NotificationEvent.StorageDestinationMissing] = new("Storage", "Destination directory not found", WARN),
            [NotificationEvent.StorageDestinationFound] = new(
                "Storage",
                "Destination directory found",
                INFO,
                IsSuccess: true
            ),
            [NotificationEvent.StorageSpaceLow] = new("Storage", "Destination storage running low", WARN),
            [NotificationEvent.PlexServerDiscovered] = new("Plex Server", "Plex server discovered", INFO),
            [NotificationEvent.PlexLibraryDiscovered] = new("Plex Library", "Plex library discovered", INFO),
            [NotificationEvent.InstanceReady] = new("Reaparr", "Reaparr ready", INFO, IsSuccess: true),
            [NotificationEvent.InstanceShutdownStarted] = new("Reaparr", "Reaparr shutting down", INFO),
        };
}
