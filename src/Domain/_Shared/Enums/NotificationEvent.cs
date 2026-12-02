namespace Reaparr.Domain;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum NotificationEvent
{
    // These IDs are persisted. Retired members remain readable but are not in the active event catalog.

    [JsonStringEnumMemberName("download.started")]
    DownloadStarted = 0,

    [JsonStringEnumMemberName("download.paused")]
    DownloadPaused = 1,

    [JsonStringEnumMemberName("download.resumed")]
    DownloadResumed = 2,

    [JsonStringEnumMemberName("download.finished")]
    DownloadFinished = 3,

    [JsonStringEnumMemberName("download.completed")]
    DownloadCompleted = 4,

    [JsonStringEnumMemberName("download.failed")]
    DownloadFailed = 5,

    [JsonStringEnumMemberName("library_sync.started")]
    LibrarySyncStarted = 6,

    [JsonStringEnumMemberName("library_sync.update")]
    LibrarySyncUpdate = 7,

    [JsonStringEnumMemberName("library_sync.completed")]
    LibrarySyncCompleted = 8,

    [JsonStringEnumMemberName("library_sync.failed")]
    LibrarySyncFailed = 9,

    [JsonStringEnumMemberName("plex_access.server_granted")]
    PlexAccessServerGranted = 10,

    [JsonStringEnumMemberName("plex_access.server_revoked")]
    PlexAccessServerRevoked = 11,

    [JsonStringEnumMemberName("plex_access.library_granted")]
    PlexAccessLibraryGranted = 12,

    [JsonStringEnumMemberName("plex_access.library_revoked")]
    PlexAccessLibraryRevoked = 13,

    [JsonStringEnumMemberName("plex_connectivity.server_offline")]
    PlexConnectivityServerOffline = 14,

    [JsonStringEnumMemberName("plex_connectivity.server_online")]
    PlexConnectivityServerOnline = 15,

    [JsonStringEnumMemberName("plex_account.credentials_rejected")]
    PlexAccountCredentialsRejected = 16,

    [JsonStringEnumMemberName("plex_account.credentials_restored")]
    PlexAccountCredentialsRestored = 17,

    [JsonStringEnumMemberName("library_inventory.changed")]
    LibraryInventoryChanged = 18,

    [JsonStringEnumMemberName("reaparr_update.available")]
    ReaparrUpdateAvailable = 19,

    [JsonStringEnumMemberName("sonarr.unreachable")]
    SonarrUnreachable = 20,

    [JsonStringEnumMemberName("sonarr.reachable")]
    SonarrReachable = 21,

    [JsonStringEnumMemberName("sonarr.credentials_rejected")]
    SonarrCredentialsRejected = 22,

    [JsonStringEnumMemberName("sonarr.credentials_restored")]
    SonarrCredentialsRestored = 23,

    [JsonStringEnumMemberName("radarr.unreachable")]
    RadarrUnreachable = 24,

    [JsonStringEnumMemberName("radarr.reachable")]
    RadarrReachable = 25,

    [JsonStringEnumMemberName("radarr.credentials_rejected")]
    RadarrCredentialsRejected = 26,

    [JsonStringEnumMemberName("radarr.credentials_restored")]
    RadarrCredentialsRestored = 27,

    [JsonStringEnumMemberName("storage_health.destination_missing")]
    StorageDestinationMissing = 28,

    [JsonStringEnumMemberName("storage_health.destination_found")]
    StorageDestinationFound = 29,

    [JsonStringEnumMemberName("storage_health.space_low")]
    StorageSpaceLow = 30,

    [JsonStringEnumMemberName("storage_health.space_restored")]
    StorageSpaceRestored = 31,

    [JsonStringEnumMemberName("plex_server.discovered")]
    PlexServerDiscovered = 32,

    [JsonStringEnumMemberName("plex_library.discovered")]
    PlexLibraryDiscovered = 33,

    [JsonStringEnumMemberName("instance.ready")]
    InstanceReady = 34,

    [JsonStringEnumMemberName("instance.shutdown_started")]
    InstanceShutdownStarted = 35,

    [JsonStringEnumMemberName("notification.test")]
    Test = 36,

    [JsonStringEnumMemberName("library_media.changed")]
    LibraryMediaChanged = 37,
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
