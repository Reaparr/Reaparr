namespace Reaparr.Domain;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum NotificationEvent
{
    [JsonStringEnumMemberName("download.started")]
    DownloadStarted,

    [JsonStringEnumMemberName("download.paused")]
    DownloadPaused,

    [JsonStringEnumMemberName("download.resumed")]
    DownloadResumed,

    [JsonStringEnumMemberName("download.finished")]
    DownloadFinished,

    [JsonStringEnumMemberName("download.completed")]
    DownloadCompleted,

    [JsonStringEnumMemberName("download.failed")]
    DownloadFailed,

    [JsonStringEnumMemberName("library_sync.started")]
    LibrarySyncStarted,

    [JsonStringEnumMemberName("library_sync.update")]
    LibrarySyncUpdate,

    [JsonStringEnumMemberName("library_sync.completed")]
    LibrarySyncCompleted,

    [JsonStringEnumMemberName("library_sync.failed")]
    LibrarySyncFailed,

    [JsonStringEnumMemberName("plex_access.server_granted")]
    PlexAccessServerGranted,

    [JsonStringEnumMemberName("plex_access.server_revoked")]
    PlexAccessServerRevoked,

    [JsonStringEnumMemberName("plex_access.library_granted")]
    PlexAccessLibraryGranted,

    [JsonStringEnumMemberName("plex_access.library_revoked")]
    PlexAccessLibraryRevoked,

    [JsonStringEnumMemberName("plex_connectivity.server_offline")]
    PlexConnectivityServerOffline,

    [JsonStringEnumMemberName("plex_connectivity.server_online")]
    PlexConnectivityServerOnline,

    [JsonStringEnumMemberName("plex_account.credentials_rejected")]
    PlexAccountCredentialsRejected,

    [JsonStringEnumMemberName("plex_account.credentials_restored")]
    PlexAccountCredentialsRestored,

    [JsonStringEnumMemberName("library_inventory.changed")]
    LibraryInventoryChanged,

    [JsonStringEnumMemberName("reaparr_update.available")]
    ReaparrUpdateAvailable,

    [JsonStringEnumMemberName("sonarr.unreachable")]
    SonarrUnreachable,

    [JsonStringEnumMemberName("sonarr.reachable")]
    SonarrReachable,

    [JsonStringEnumMemberName("sonarr.credentials_rejected")]
    SonarrCredentialsRejected,

    [JsonStringEnumMemberName("sonarr.credentials_restored")]
    SonarrCredentialsRestored,

    [JsonStringEnumMemberName("radarr.unreachable")]
    RadarrUnreachable,

    [JsonStringEnumMemberName("radarr.reachable")]
    RadarrReachable,

    [JsonStringEnumMemberName("radarr.credentials_rejected")]
    RadarrCredentialsRejected,

    [JsonStringEnumMemberName("radarr.credentials_restored")]
    RadarrCredentialsRestored,

    [JsonStringEnumMemberName("storage_health.destination_missing")]
    StorageDestinationMissing,

    [JsonStringEnumMemberName("storage_health.destination_found")]
    StorageDestinationFound,

    [JsonStringEnumMemberName("storage_health.space_low")]
    StorageSpaceLow,

    [JsonStringEnumMemberName("storage_health.space_restored")]
    StorageSpaceRestored,

    [JsonStringEnumMemberName("plex_server.discovered")]
    PlexServerDiscovered,

    [JsonStringEnumMemberName("plex_library.discovered")]
    PlexLibraryDiscovered,

    [JsonStringEnumMemberName("instance.ready")]
    InstanceReady,

    [JsonStringEnumMemberName("instance.shutdown_started")]
    InstanceShutdownStarted,

    [JsonStringEnumMemberName("notification.test")]
    Test,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DownloadNotificationReason
{
    [JsonStringEnumMemberName("authentication")]
    Authentication,

    [JsonStringEnumMemberName("source_unavailable")]
    SourceUnavailable,

    [JsonStringEnumMemberName("server_unreachable")]
    ServerUnreachable,

    [JsonStringEnumMemberName("storage")]
    Storage,

    [JsonStringEnumMemberName("download_client")]
    DownloadClient,

    [JsonStringEnumMemberName("integrity")]
    Integrity,

    [JsonStringEnumMemberName("move")]
    Move,

    [JsonStringEnumMemberName("unknown")]
    Unknown,
}
