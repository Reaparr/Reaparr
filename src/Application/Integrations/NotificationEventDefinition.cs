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
            [NotificationEvent.DownloadFinished] = new(
                "Downloads",
                "Download transfer finished",
                Info,
                IsSuccess: true
            ),
            [NotificationEvent.DownloadCompleted] = new("Downloads", "Download completed", Info, IsSuccess: true),
            [NotificationEvent.DownloadFailed] = new("Downloads", "Download failed", Error),
            [NotificationEvent.LibrarySyncStarted] = new("Library Sync", "Library sync started", Info),
            [NotificationEvent.LibrarySyncUpdate] = new("Library Sync", "Library sync progress", Info),
            [NotificationEvent.LibrarySyncCompleted] = new(
                "Library Sync",
                "Library sync completed",
                Info,
                IsSuccess: true
            ),
            [NotificationEvent.LibrarySyncFailed] = new("Library Sync", "Library sync failed", Error),
            [NotificationEvent.PlexAccessServerGranted] = new(
                "Plex Access",
                "Plex server access granted",
                Info,
                IsSuccess: true
            ),
            [NotificationEvent.PlexAccessServerRevoked] = new("Plex Access", "Plex server access revoked", Warn),
            [NotificationEvent.PlexAccessLibraryGranted] = new(
                "Plex Access",
                "Plex library access granted",
                Info,
                IsSuccess: true
            ),
            [NotificationEvent.PlexAccessLibraryRevoked] = new("Plex Access", "Plex library access revoked", Warn),
            [NotificationEvent.PlexConnectivityServerOffline] = new(
                "Plex Connectivity",
                "Plex server unreachable",
                Warn
            ),
            [NotificationEvent.PlexConnectivityServerOnline] = new(
                "Plex Connectivity",
                "Plex server reachable again",
                Info,
                IsSuccess: true
            ),
            [NotificationEvent.PlexAccountCredentialsRejected] = new(
                "Plex Account Health",
                "Plex credentials rejected",
                Error
            ),
            [NotificationEvent.PlexAccountCredentialsRestored] = new(
                "Plex Account Health",
                "Plex credentials working again",
                Info,
                IsSuccess: true
            ),
            [NotificationEvent.LibraryInventoryChanged] = new("Library Inventory", "Library inventory changed", Info),
            [NotificationEvent.ReaparrUpdateAvailable] = new("Reaparr Updates", "Reaparr update available", Info),
            [NotificationEvent.SonarrUnreachable] = new("Sonarr", "Sonarr unreachable", Warn),
            [NotificationEvent.SonarrReachable] = new("Sonarr", "Sonarr reachable again", Info, IsSuccess: true),
            [NotificationEvent.SonarrCredentialsRejected] = new("Sonarr", "Sonarr credentials rejected", Error),
            [NotificationEvent.SonarrCredentialsRestored] = new(
                "Sonarr",
                "Sonarr credentials working again",
                Info,
                IsSuccess: true
            ),
            [NotificationEvent.RadarrUnreachable] = new("Radarr", "Radarr unreachable", Warn),
            [NotificationEvent.RadarrReachable] = new("Radarr", "Radarr reachable again", Info, IsSuccess: true),
            [NotificationEvent.RadarrCredentialsRejected] = new("Radarr", "Radarr credentials rejected", Error),
            [NotificationEvent.RadarrCredentialsRestored] = new(
                "Radarr",
                "Radarr credentials working again",
                Info,
                IsSuccess: true
            ),
            [NotificationEvent.StorageDestinationMissing] = new(
                "Storage Health",
                "Destination directory not found",
                Warn
            ),
            [NotificationEvent.StorageDestinationFound] = new(
                "Storage Health",
                "Destination directory found again",
                Info,
                IsSuccess: true
            ),
            [NotificationEvent.StorageSpaceLow] = new("Storage Health", "Destination storage running low", Warn),
            [NotificationEvent.StorageSpaceRestored] = new(
                "Storage Health",
                "Destination storage recovered",
                Info,
                IsSuccess: true
            ),
            [NotificationEvent.PlexServerDiscovered] = new("Plex Server Management", "Plex server discovered", Info),
            [NotificationEvent.PlexLibraryDiscovered] = new("Plex Library Management", "Plex library discovered", Info),
            [NotificationEvent.InstanceReady] = new("Reaparr Lifecycle", "Reaparr ready", Info, IsSuccess: true),
            [NotificationEvent.InstanceShutdownStarted] = new("Reaparr Lifecycle", "Reaparr shutting down", Info),
        };
}
