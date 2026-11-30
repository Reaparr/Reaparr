# Issue #687 — External notification integrations

**Status:** Producer wiring needs to be restored. The [reimplementation checklist](#current-producer-reimplementation-checklist) supersedes older producer instructions where they differ. **Issue:** [Reaparr/Reaparr#687](https://github.com/Reaparr/Reaparr/issues/687).

Add Reaparr-wide **external event subscriptions** for automation and alerting. Users can route download milestones and failures, Plex access and connectivity changes, account health, library sync and inventory changes, server and library administration, Sonarr and Radarr health, storage availability and capacity, update availability, and Reaparr lifecycle events to independently configured Webhook or Apprise integrations. Both transports carry the same versioned event data so receivers can identify the affected resources and decide what to do. Post-processing completed files in n8n is one use case, not the scope of the feature. Keep in-app notifications and the qBittorrent-compatible API unchanged.

## Agreed cutover

- Producers hand immutable facts to named `INotificationIntegration` methods. The dispatcher uses `NotificationEvent` and `LogLevel`. The flat `NotificationEvent` enum owns the dotted JSON names used by delivery payloads and subscription settings; the catalog provides display metadata for subscribable events only. Apprise's `success` is a transport presentation for positive informational events, not a separate log level.
- Keep both transports and the full catalog. Persist only Webhook and Apprise integration configuration in separate tables, in one replacement EF migration. No database needs upgrading from the discarded feature schema. Remove all notification-only producer columns, snapshot tables and delivery records.
- Compare transitions with existing database facts. Preserve Plex credential cleanup. Omit unavailable history. Remove the library sync run ID from jobs, progress, and notification contracts without replacing it. Existing queue ownership checks remain internal.
- Read destination existence and free space on demand when listing saved folders. Use that one observation for the response and storage notifications; do not add capacity properties to the folder entity or persist observations. Storage notifications can repeat. Do not infer recovery from a healthy reading. Update availability can also repeat.
- This cutover supersedes any older producer/schema details below that require additional durable state. Keep wire names, subscriptions, payload shape, queue settings and fire-and-forget behavior except where the observations above change the evidence available.

## Delivery and configuration

- Show category and individual event checkboxes per integration. Category checkboxes select or clear the events in that category and show a mixed state when only some are selected. Persist explicit event selections.
- Delivery remains **fire-and-forget**, including Test and shutdown. Producers use a nonblocking `TryWrite` into a bounded in-memory ingress (256 events). A background router resolves subscriptions and routes immutable work to per-integration FIFOs (32 pending sends per integration, 512 pending sends total). If a limit is reached, drop the new item at that boundary; never wait or evict older items. No durable queue, retries, replay, delivery history, or shutdown drain.
- Pace each integration independently: one active HTTP request, with starts **at least one second apart** on a monotonic clock. If a request takes longer than a second, the next can start as soon as it finishes. Limit active HTTP requests to 16 process-wide; if a ready integration cannot acquire a slot immediately, drop that send and apply the same pacing before its next opportunity. A slow receiver occupies at most one slot. Reclaim idle integration lanes once empty and past their pacing interval. There is no ordering guarantee across integrations.
- Use one shared standard .NET `HttpClient` with its default timeout and TLS validation, `AllowAutoRedirect = false`, and `UseCookies = false`. Set auth per request; do not use the application's retry-enabled `DefaultClientName` pipeline or change it for existing callers. Shutdown closes intake, cancels active work and discards pending work without waiting for delivery. The shutdown event itself may not reach its destination.
- Do not store attempts, outcomes, timestamps, response bodies, or delivery or test history anywhere, including logs. Contain detached exceptions without changing the triggering operation. Persisting health or inventory baselines is independent of delivery and does not record attempts.
- Webhook: `POST` JSON to a user-configured HTTP(S) URL with one optional secret header (name and value). Permit private/LAN URLs. Use existing TLS validation, do not follow redirects, validate header syntax, and reject routing/framing headers. Restrict configuration to authorized users, mask credentials on reads, and never log credentials or URL query strings. Document HTTPS and trusted receivers for both transports: event data can contain file paths. A 2xx response does not prove downstream processing succeeded.
- Test uses `notification.test` and targets only the selected saved integration, even if disabled or unsubscribed. Apply the same queue and pacing rules. Return HTTP 202 only when admitted to ingress (“Test notification requested. Check the destination.”); return HTTP 503 if ingress is full or closed. A 202 is not delivery confirmation: later capacity limits can still drop the send. Store no attempt or result.

## Event contract v1

Every event has exactly these top-level JSON properties. For each event below, its bullet list is the **complete** set of properties inside `data`; there are no inherited data fields.

- `eventId` — UUID string, generated once per occurrence and shared across destinations.
- `eventType` — string, exactly the event heading below.
- `schemaVersion` — integer, always `1`.
- `occurredAt` — RFC 3339 UTC string, time the source recorded or observed the occurrence.
- `data` — JSON object with the properties listed for that event.

Properties are required unless explicitly optional. Omit unknown optional values; do not send `null`, placeholder names, or sentinel IDs. Integer IDs identify Reaparr records; UUIDs are strings. Byte values are non-negative integers. Consumers should ignore unknown properties. Categories are UI groupings, not JSON fields. Keep wire identifiers stable; version breaking changes.

`plexLibraryType` uses the existing `PlexMediaType` string spelling for library records: `Movie`, `TvShow`, `MusicArtist`, `PhotoAlbum`, `OtherVideos`, `Games`, or `Unknown` if that is the stored type. Progress item `mediaType` uses `PlexMediaType` too, including its child types.

### 1. Downloads

Snapshot the actual display names and file task media title. `filePath` is absolute in Reaparr's filesystem. Before Completed it identifies the relevant phase target and may not exist; only Completed identifies verified final output. Document path mapping for remote consumers. `torrentCategory` comes from the actual associated saved Sonarr/Radarr integration, never from media type. Use the existing `DownloadTaskProgress` wire names `dataTotal` and `dataReceived` for expected size and measured received bytes. `downloadStatus` uses the existing status spelling.

#### `download.queued`
Fresh actionable queue admission. Apprise: Download queued / `info`.

- `downloadTaskId` — UUID of the file task.
- `plexServerId` — integer source server ID.
- `plexServerDisplayName` — string, source server display name.
- `plexLibraryId` — integer source library ID.
- `plexLibraryDisplayName` — string, source library display name.
- `plexLibraryType` — string enum, saved `PlexLibrary.Type`.
- `mediaDisplayName` — string, file task's media title.
- `fileName` — optional string, basename when known.
- `filePath` — optional string, resolved planned download path; the file may not exist.
- `downloadStatus` — string, `Queued`.
- `torrentCategory` — optional string, actual associated category.
- `dataTotal` — optional integer, known expected transfer size in bytes.

#### `download.started`
Fresh transfer actually begins. Apprise: Download started / `info`.

- `downloadTaskId` — UUID of the file task.
- `plexServerId` — integer source server ID.
- `plexServerDisplayName` — string, source server display name.
- `plexLibraryId` — integer source library ID.
- `plexLibraryDisplayName` — string, source library display name.
- `plexLibraryType` — string enum, saved `PlexLibrary.Type`.
- `mediaDisplayName` — string, file task's media title.
- `fileName` — optional string, basename when known.
- `filePath` — optional string, resolved path used for the active download.
- `downloadStatus` — string, `Downloading`.
- `torrentCategory` — optional string, actual associated category.
- `dataTotal` — optional integer, known expected transfer size in bytes.

#### `download.paused`
Active transfer or move commits a pause. Apprise: Download paused / `info`.

- `downloadTaskId` — UUID of the file task.
- `plexServerId` — integer source server ID.
- `plexServerDisplayName` — string, source server display name.
- `plexLibraryId` — integer source library ID.
- `plexLibraryDisplayName` — string, source library display name.
- `plexLibraryType` — string enum, saved `PlexLibrary.Type`.
- `mediaDisplayName` — string, file task's media title.
- `fileName` — optional string, basename when known.
- `filePath` — optional string, resolved target of the paused transfer or move; may be partial.
- `downloadStatus` — string, `Paused`, `AutoPaused`, `MovePaused`, or `AutoMovePaused`.
- `torrentCategory` — optional string, actual associated category.
- `mode` — string, `manual` for a user/client action or `automatic` for system action.
- `dataReceived` — optional integer, bytes received from the media source, not moved bytes.

#### `download.resumed`
Previously paused work actually continues. Apprise: Download resumed / `info`.

- `downloadTaskId` — UUID of the file task.
- `plexServerId` — integer source server ID.
- `plexServerDisplayName` — string, source server display name.
- `plexLibraryId` — integer source library ID.
- `plexLibraryDisplayName` — string, source library display name.
- `plexLibraryType` — string enum, saved `PlexLibrary.Type`.
- `mediaDisplayName` — string, file task's media title.
- `fileName` — optional string, basename when known.
- `filePath` — optional string, resolved target of the resumed transfer or move.
- `downloadStatus` — string, `Downloading` for transfer or `Moving` for move.
- `torrentCategory` — optional string, actual associated category.
- `mode` — string, `manual` or `automatic`, describing the resume action.
- `dataReceived` — optional integer, bytes received from the media source.

#### `download.stopped`
Explicit stop commits. Apprise: Download stopped / `warning`.

- `downloadTaskId` — UUID of the file task.
- `plexServerId` — integer source server ID.
- `plexServerDisplayName` — string, source server display name.
- `plexLibraryId` — integer source library ID.
- `plexLibraryDisplayName` — string, source library display name.
- `plexLibraryType` — string enum, saved `PlexLibrary.Type`.
- `mediaDisplayName` — string, file task's media title.
- `fileName` — optional string, basename when known.
- `filePath` — optional string, resolved target captured before stop/cleanup; it may have been deleted.
- `downloadStatus` — string, `Stopped`.
- `torrentCategory` — optional string, actual associated category.
- `dataReceived` — optional integer, cumulative bytes received before reset.

#### `download.finished`
Transfer finishes; the final move is not certified. Apprise: Download transfer finished / `success`.

- `downloadTaskId` — UUID of the file task.
- `plexServerId` — integer source server ID.
- `plexServerDisplayName` — string, source server display name.
- `plexLibraryId` — integer source library ID.
- `plexLibraryDisplayName` — string, source library display name.
- `plexLibraryType` — string enum, saved `PlexLibrary.Type`.
- `mediaDisplayName` — string, file task's media title.
- `fileName` — optional string, basename when known.
- `filePath` — optional string, actual finished transfer output when known; the move may immediately relocate it.
- `downloadStatus` — string, `DownloadFinished`.
- `torrentCategory` — optional string, actual associated category.
- `dataReceived` — optional integer, measured bytes received from the media source.

#### `download.completed`
The completed write follows verified final output. Apprise: Download completed / `success`.

- `downloadTaskId` — UUID of the file task.
- `plexServerId` — integer source server ID.
- `plexServerDisplayName` — string, source server display name.
- `plexLibraryId` — integer source library ID.
- `plexLibraryDisplayName` — string, source library display name.
- `plexLibraryType` — string enum, saved `PlexLibrary.Type`.
- `mediaDisplayName` — string, file task's media title.
- `fileName` — optional string, basename of the final output.
- `filePath` — string, actual final absolute output path, not a configured or guessed destination.
- `downloadStatus` — string, `Completed`.
- `torrentCategory` — optional string, actual associated category.
- `dataReceived` — optional integer, measured bytes received from the media source; not the final output file length.
- `finalBytes` — optional integer, measured size of the final file. This is output metadata, not a `DownloadTaskProgress` metric.

#### `download.failed`
An attempt cannot proceed and no internal retry is pending. Apprise: Download failed / `failure`.

- `downloadTaskId` — UUID of the file task.
- `plexServerId` — integer source server ID.
- `plexServerDisplayName` — string, source server display name.
- `plexLibraryId` — integer source library ID.
- `plexLibraryDisplayName` — string, source library display name.
- `plexLibraryType` — string enum, saved `PlexLibrary.Type`.
- `mediaDisplayName` — string, file task's media title.
- `fileName` — optional string, basename when known.
- `filePath` — optional string, resolved target of the failed phase; it may never have existed.
- `downloadStatus` — string, `ServerUnreachable`, `AuthError`, `StorageError`, `SourceUnavailable`, `DownloadClientError`, `IntegrityError`, `MoveError`, or `Error`.
- `torrentCategory` — optional string, actual associated category.
- `reason` — string, respectively `server_unreachable`, `authentication`, `storage`, `source_unavailable`, `download_client`, `integrity`, `move`, or `unknown` for those statuses.

### 2. Library Sync

#### `library_sync.queued`
New run is admitted. Apprise: Library sync queued / `info`.

- `plexServerId` — integer source server ID.
- `plexServerDisplayName` — string, source server display name.
- `plexLibraryId` — integer synced library ID.
- `plexLibraryDisplayName` — string, synced library display name.
- `plexLibraryType` — string enum, saved `PlexLibrary.Type`.

#### `library_sync.started`
The admitted run actually starts. Apprise: Library sync started / `info`.

- `plexServerId` — integer source server ID.
- `plexServerDisplayName` — string, source server display name.
- `plexLibraryId` — integer synced library ID.
- `plexLibraryDisplayName` — string, synced library display name.
- `plexLibraryType` — string enum, saved `PlexLibrary.Type`.

#### `library_sync.update`
An active run reports changed counts or expected totals from `LibrarySyncProgressDTO`. Apprise: Library sync progress / `info`.

- `plexServerId` — integer source server ID.
- `plexServerDisplayName` — string, source server display name.
- `plexLibraryId` — integer synced library ID.
- `plexLibraryDisplayName` — string, synced library display name.
- `plexLibraryType` — string enum, saved `PlexLibrary.Type`.
- `received` — integer, aggregate received items.
- `total` — optional integer, aggregate expected items, omitted until every item total is known.
- `percentage` — optional number in 0–100, existing aggregate percentage when `total` is known.
- `timeRemaining` — optional string, .NET invariant `TimeSpan` format, estimated remaining time when known.
- `isComplete` — boolean, all progress items are complete; not proof the sync has committed.
- `items` — array of progress objects, each with:
  - `mediaType` — enum string, existing progress item's `PlexMediaType`.
  - `received` — integer, received items for this media type.
  - `total` — optional integer, expected items for this type; omit the internal negative sentinel.
  - `percentage` — optional number in 0–100, existing per-item percentage when total is known.
  - `timeRemaining` — optional string, .NET invariant `TimeSpan` format, per-type estimate when known.
  - `isComplete` — boolean, expected count reached.

#### `library_sync.completed`
Success is committed. Apprise: Library sync completed / `success`.

- `plexServerId` — integer source server ID.
- `plexServerDisplayName` — string, source server display name.
- `plexLibraryId` — integer synced library ID.
- `plexLibraryDisplayName` — string, synced library display name.
- `plexLibraryType` — string enum, saved `PlexLibrary.Type`.

#### `library_sync.failed`
Terminal failure is committed. Apprise: Library sync failed / `failure`.

- `plexServerId` — integer source server ID.
- `plexServerDisplayName` — string, source server display name.
- `plexLibraryId` — integer synced library ID.
- `plexLibraryDisplayName` — string, synced library display name.
- `plexLibraryType` — string enum, saved `PlexLibrary.Type`.
- `reason` — string, `server_unreachable` if explicitly known on a terminal outcome, otherwise `operation_failed`.

#### `library_sync.cancelled`
Cancellation commits, including before start. Apprise: Library sync cancelled / `warning`.

- `plexServerId` — integer source server ID.
- `plexServerDisplayName` — string, source server display name.
- `plexLibraryId` — integer synced library ID.
- `plexLibraryDisplayName` — string, synced library display name.
- `plexLibraryType` — string enum, saved `PlexLibrary.Type`.

### 3. Plex Access

Only authoritative Plex permission observations count. Initial discovery emits grants. Authentication rejection, timeout, incomplete response, local deletion, and local disable do not prove revocation.

#### `plex_access.server_granted`
Server access newly observed for the account. Apprise: Plex server access granted / `success`.

- `accountId` — integer affected account ID.
- `accountDisplayName` — string, affected account display name.
- `plexServerId` — integer affected server ID.
- `plexServerDisplayName` — string, affected server display name.
- `reason` — string, `initial_discovery` for the first authoritative account snapshot or `permission_change` thereafter.
- `plexLibraries` — optional array of confirmed accessible libraries from the same refresh; omit when library discovery is inconclusive, use `[]` only for confirmed empty. Each object has:
  - `plexLibraryId` — integer library ID.
  - `plexLibraryDisplayName` — string, library display name.
  - `plexLibraryType` — string enum, saved `PlexLibrary.Type`.

#### `plex_access.server_revoked`
Authoritative refresh confirms prior access was lost. Apprise: Plex server access revoked / `warning`.

- `accountId` — integer affected account ID.
- `accountDisplayName` — string, affected account display name.
- `plexServerId` — integer affected server ID.
- `plexServerDisplayName` — string, affected server display name.
- `reason` — string, `permission_change`.
- `lostPlexLibraries` — array of previously confirmed libraries lost for this account/server, empty if none known lost. Each object has:
  - `plexLibraryId` — integer lost library ID.
  - `plexLibraryDisplayName` — string, library display name before access loss.
  - `plexLibraryType` — string enum, saved `PlexLibrary.Type` before access loss.
  - `mediaCounts` — optional object from the last successful local sync, omitted if unknown. Applicable integer properties: `movieCount` (movies); `tvShowCount`, `seasonCount`, `episodeCount` (TV); `musicArtistCount`, `musicAlbumCount`, `musicTrackCount` (music); `photoAlbumCount`, `photoImageCount`, `photoClipCount` (photos); `otherVideoCount` (other videos). Include known zeros; omit inapplicable keys.

#### `plex_access.library_granted`
Library access newly observed for the account. Apprise: Plex library access granted / `success`.

- `accountId` — integer affected account ID.
- `accountDisplayName` — string, affected account display name.
- `plexServerId` — integer owning server ID.
- `plexServerDisplayName` — string, owning server display name.
- `plexLibraryId` — integer affected library ID.
- `plexLibraryDisplayName` — string, affected library display name.
- `plexLibraryType` — string enum, saved `PlexLibrary.Type`.
- `reason` — string, `initial_discovery` for the first authoritative account/server snapshot or `permission_change` thereafter.
- `mediaCounts` — optional object from the last successful local sync, omitted if unknown. Applicable integer properties: `movieCount` (movies); `tvShowCount`, `seasonCount`, `episodeCount` (TV); `musicArtistCount`, `musicAlbumCount`, `musicTrackCount` (music); `photoAlbumCount`, `photoImageCount`, `photoClipCount` (photos); `otherVideoCount` (other videos). Include known zeros; omit inapplicable keys.

#### `plex_access.library_revoked`
Authoritative refresh confirms prior access was lost, including via confirmed server permission loss. Apprise: Plex library access revoked / `warning`.

- `accountId` — integer affected account ID.
- `accountDisplayName` — string, affected account display name.
- `plexServerId` — integer owning server ID.
- `plexServerDisplayName` — string, owning server display name.
- `plexLibraryId` — integer affected library ID.
- `plexLibraryDisplayName` — string, affected library display name.
- `plexLibraryType` — string enum, saved `PlexLibrary.Type` before access loss.
- `reason` — string, `permission_change`.
- `lostMediaCounts` — optional object from the last successful local sync before revocation, omitted if unknown. Applicable integer properties: `movieCount` (movies); `tvShowCount`, `seasonCount`, `episodeCount` (TV); `musicArtistCount`, `musicAlbumCount`, `musicTrackCount` (music); `photoAlbumCount`, `photoImageCount`, `photoClipCount` (photos); `otherVideoCount` (other videos). Include known zeros; omit inapplicable keys.

### 4. Plex Connectivity

Use the existing aggregate anonymous identity checks. First observation is silent; individual URL failures, cancellation and administrative disable are not outages.

#### `plex_connectivity.server_offline`
Known online becomes conclusively offline. Apprise: Plex server unreachable / `warning`.

- `plexServerId` — integer probed server ID.
- `plexServerDisplayName` — string, probed server display name.
- `lastSeenAt` — RFC 3339 UTC string, last successful anonymous probe observed before the outage.

#### `plex_connectivity.server_online`
Known offline becomes online. Apprise: Plex server reachable again / `success`.

- `plexServerId` — integer probed server ID.
- `plexServerDisplayName` — string, probed server display name.
- `offlineDurationSeconds` — optional integer, omitted when existing probe records do not establish the outage start.

### 5. Plex Account Health

Observe saved-account validation. A revoked Plex token or a password change can invalidate the saved credentials; the validation response does not prove which happened. Use the saved validation flag as the baseline; it does not distinguish initial validation from a previous rejection. Unsaved credentials, failed permission lookups and transient failures do not change the credential state.

#### `plex_account.credentials_rejected`
Known-valid credentials are explicitly rejected. Apprise: Plex credentials rejected / `failure`.

- `accountId` — integer validated account ID.
- `accountDisplayName` — string, validated account display name.

#### `plex_account.credentials_restored`
Previously rejected credentials are confirmed working. Apprise: Plex credentials working again / `success`.

- `accountId` — integer validated account ID.
- `accountDisplayName` — string, validated account display name.

### 6. Library Inventory

#### `library_inventory.changed`
Successful authoritative sync commits a nonzero logical membership delta. Count top-level movies, shows, artists, other videos or photo albums by source identity, not nested files or forced rebuild writes. Complete empty snapshots can count removals; partial or failed syncs cannot. Apprise: Library inventory changed / `info`.

- `plexServerId` — integer source server ID.
- `plexServerDisplayName` — string, source server display name.
- `plexLibraryId` — integer synced library ID.
- `plexLibraryDisplayName` — string, synced library display name.
- `plexLibraryType` — string enum, saved `PlexLibrary.Type`.
- `createdMovies` — integer, logical additions for Movie libraries only.
- `deletedMovies` — integer, logical removals for Movie libraries only.
- `createdTvShows` — integer, logical additions for TvShow libraries only.
- `deletedTvShows` — integer, logical removals for TvShow libraries only.
- `createdArtists` — integer, logical additions for MusicArtist libraries only.
- `deletedArtists` — integer, logical removals for MusicArtist libraries only.
- `createdOtherVideos` — integer, logical additions for OtherVideos libraries only.
- `deletedOtherVideos` — integer, logical removals for OtherVideos libraries only.
- `createdPhotoAlbums` — integer, logical additions for PhotoAlbum libraries only.
- `deletedPhotoAlbums` — integer, logical removals for PhotoAlbum libraries only.
- `initialDiscovery` — boolean, true only on the first successful authoritative inventory for the library.

Include exactly the pair for the affected type, including zero on either side. The names match the sync reports; the values are logical changes, not forced-refresh row-write counts.

### 7. Reaparr Updates

#### `reaparr_update.available`
An existing successful update check first reports a newer offered version for the installed version. Apprise: Reaparr update available / `info`.

- `currentVersion` — string, installed version from the check.
- `availableVersion` — string, offered version from the check.
- `releaseUrls` — array of distinct absolute HTTPS release-page URLs in the check's release-note order, newest first; `[]` when no verified links are available.

### 8. Sonarr

Only existing saved Sonarr tests count, including startup and user-requested tests of saved settings. Keep reachability separate from credential validity. First conclusive observations are silent.

#### `sonarr.unreachable`
Known reachable → transport failure. Apprise: Sonarr unreachable / `warning`.

- `integrationId` — UUID of the saved Sonarr integration, not the receiving integration.
- `displayName` — string, saved Sonarr integration display name.

#### `sonarr.reachable`
Known unreachable → upstream HTTP response. Apprise: Sonarr reachable again / `success`.

- `integrationId` — UUID of the saved Sonarr integration.
- `displayName` — string, saved Sonarr integration display name.

#### `sonarr.credentials_rejected`
Previously accepted key → explicit upstream 401/403. Apprise: Sonarr credentials rejected / `failure`.

- `integrationId` — UUID of the saved Sonarr integration.
- `displayName` — string, saved Sonarr integration display name.

#### `sonarr.credentials_restored`
Previously rejected key → successful authenticated validation. Apprise: Sonarr credentials working again / `success`.

- `integrationId` — UUID of the saved Sonarr integration.
- `displayName` — string, saved Sonarr integration display name.

### 9. Radarr

Only existing saved Radarr tests count, including startup and user-requested tests of saved settings. Keep reachability separate from credential validity. First conclusive observations are silent.

#### `radarr.unreachable`
Known reachable → transport failure. Apprise: Radarr unreachable / `warning`.

- `integrationId` — UUID of the saved Radarr integration, not the receiving integration.
- `displayName` — string, saved Radarr integration display name.

#### `radarr.reachable`
Known unreachable → upstream HTTP response. Apprise: Radarr reachable again / `success`.

- `integrationId` — UUID of the saved Radarr integration.
- `displayName` — string, saved Radarr integration display name.

#### `radarr.credentials_rejected`
Previously accepted key → explicit upstream 401/403. Apprise: Radarr credentials rejected / `failure`.

- `integrationId` — UUID of the saved Radarr integration.
- `displayName` — string, saved Radarr integration display name.

#### `radarr.credentials_restored`
Previously rejected key → successful authenticated validation. Apprise: Radarr credentials working again / `success`.

- `integrationId` — UUID of the saved Radarr integration.
- `displayName` — string, saved Radarr integration display name.

### 10. Storage Health

Observe configured destinations when Reaparr lists saved folders. Report the current directory existence and available capacity of the filesystem containing the folder. A valid reading at or below **10% free** reports a low-space observation. These events may repeat on each listing; missing capacity is not zero.

#### `storage_health.destination_missing`
The current directory check cannot find the destination. Apprise: Destination directory not found / `warning`.

- `folderPathId` — integer configured destination folder ID.
- `folderName` — string, configured folder display name, not its path.

#### `storage_health.destination_found`
The current directory check finds the destination. Apprise: Destination directory found / `success`.

- `folderPathId` — integer configured destination folder ID.
- `folderName` — string, configured folder display name.
- `freeBytes` — optional integer, bytes available to the process.
- `totalBytes` — optional positive integer, filesystem size in bytes.
- `freePercent` — optional JSON number, `100 × freeBytes / totalBytes`.

#### `storage_health.space_low`
The current valid reading is at or below 10% free. Apprise: Destination storage running low / `warning`.

- `folderPathId` — integer configured destination folder ID.
- `folderName` — string, configured folder display name.
- `freeBytes` — integer, bytes available to the process.
- `totalBytes` — positive integer, filesystem size in bytes.
- `freePercent` — JSON number, `100 × freeBytes / totalBytes`.
- `thresholdPercent` — integer, `10`.

#### `storage_health.space_restored`
Reserved for recovery backed by historical evidence. Folder listings do not emit it because they do not persist low-space history.

- `folderPathId` — integer configured destination folder ID.
- `folderName` — string, configured folder display name.
- `freeBytes` — integer, bytes available to the process.
- `totalBytes` — positive integer, filesystem size in bytes.
- `freePercent` — JSON number, `100 × freeBytes / totalBytes`.
- `thresholdPercent` — integer, `15`.

### 11. Plex Server Management

#### `plex_server.discovered`
Authoritative discovery creates a server record. Apprise: Plex server discovered / `info`.

- `plexServerId` — integer created server ID.
- `plexServerDisplayName` — string, created server display name.

#### `plex_server.enabled`
Committed administrative enable. Apprise: Plex server enabled / `info`.

- `plexServerId` — integer enabled server ID.
- `plexServerDisplayName` — string, enabled server display name.

#### `plex_server.disabled`
Committed administrative disable. Apprise: Plex server disabled / `warning`.

- `plexServerId` — integer disabled server ID.
- `plexServerDisplayName` — string, disabled server display name.

#### `plex_server.removed`
Server deletion commits. Apprise: Plex server removed / `warning`.

- `plexServerId` — integer removed server ID.
- `plexServerDisplayName` — string, server display name before deletion.

### 12. Plex Library Management

#### `plex_library.discovered`
Authoritative discovery creates a library record. Apprise: Plex library discovered / `info`.

- `plexServerId` — integer owning server ID.
- `plexServerDisplayName` — string, owning server display name.
- `plexLibraryId` — integer created library ID.
- `plexLibraryDisplayName` — string, created library display name.
- `plexLibraryType` — string enum, saved `PlexLibrary.Type`.

#### `plex_library.enabled`
Committed administrative enable. Apprise: Plex library enabled / `info`.

- `plexServerId` — integer owning server ID.
- `plexServerDisplayName` — string, owning server display name.
- `plexLibraryId` — integer enabled library ID.
- `plexLibraryDisplayName` — string, enabled library display name.
- `plexLibraryType` — string enum, saved `PlexLibrary.Type`.

#### `plex_library.disabled`
Committed administrative disable. Apprise: Plex library disabled / `warning`.

- `plexServerId` — integer owning server ID.
- `plexServerDisplayName` — string, owning server display name.
- `plexLibraryId` — integer disabled library ID.
- `plexLibraryDisplayName` — string, disabled library display name.
- `plexLibraryType` — string enum, saved `PlexLibrary.Type`.

#### `plex_library.removed`
Library deletion commits, including a real cascade from server deletion. Apprise: Plex library removed / `warning`.

- `plexServerId` — integer owning server ID before deletion.
- `plexServerDisplayName` — string, owning server display name before deletion.
- `plexLibraryId` — integer removed library ID.
- `plexLibraryDisplayName` — string, library display name before deletion.
- `plexLibraryType` — string enum, saved `PlexLibrary.Type` before deletion.

#### `plex_library.default_destination_changed`
A different explicit override is saved or the existing override clears. Apprise: Plex library destination changed / `info`.

- `plexServerId` — integer owning server ID.
- `plexServerDisplayName` — string, owning server display name.
- `plexLibraryId` — integer affected library ID.
- `plexLibraryDisplayName` — string, affected library display name.
- `plexLibraryType` — string enum, saved `PlexLibrary.Type`.
- `previousFolderPathId` — optional integer, previous override ID; absent if there was no override.
- `folderPathId` — optional integer, new override ID; absent when cleared.

### 13. Reaparr Lifecycle

#### `instance.ready`
Host starts successfully and notification configuration is available. Apprise: Reaparr ready / `success`.

- `instanceRunId` — UUID generated once per host process.
- `version` — string, running Reaparr version.

#### `instance.shutdown_started`
Host begins stopping. Dispatch once and never wait; shutdown delivery is not guaranteed. Apprise: Reaparr shutdown started / `warning` (`failure` for `fatal_error`).

- `instanceRunId` — UUID of the stopping process, shared with Ready.
- `version` — string, running Reaparr version.
- `reason` — string, `fatal_error` only for an identified fatal path that initiated host shutdown; otherwise `host_stopping`.

There is no next-start crash inference. Hard kills, power loss, and fatal errors that never reach the host stopping callback cannot emit the event.

### Test send (not a subscription)

#### `notification.test`
Requested from the settings page for one saved integration. Apprise: Reaparr test notification / `info`.

- `integrationId` — UUID of the selected notification integration, not a Sonarr or Radarr integration.

## Apprise transport

Reuse the exact serialized event envelope used for Webhook delivery, including IDs, display names, applicable paths, and optional-field omission. The only difference is transport wrapping. Configure an external Apprise API base URL, saved Config ID, optional tag selector and authentication if needed. Store no downstream service URLs or credentials in Reaparr. The [Apprise saved-config endpoint](https://github.com/caronc/apprise-api#persistent-stateful-storage-solution) accepts `POST /notify/{Config ID}` with `Content-Type: application/json`. The [upstream notify form](https://github.com/caronc/apprise-api/blob/master/apprise_api/api/forms.py) declares `body` as a string field, and the documented message formats are `text`, `markdown`, and `html`, not `json`. Send valid JSON **as a serialized string inside `body`**, not as an object or as the whole Apprise request.

- `title` — string, title listed on the event.
- `body` — string, the complete serialized Reaparr event envelope without a prefix or separate summary.
- `type` — string, severity listed on the event: `info`, `success`, `warning`, or `failure`.
- `format` — string, `text`; this tells Apprise not to treat the JSON message as Markdown or HTML.
- `tag` — optional string, configured selector; required by some Apprise access modes. Do not inject `all` or broaden an existing selector.

```json
{
  "title": "Reaparr test notification",
  "body": "{\"eventId\":\"71a0b066-4853-4dda-867b-c92e5c764ac4\",\"eventType\":\"notification.test\",\"schemaVersion\":1,\"occurredAt\":\"2026-11-27T12:00:00Z\",\"data\":{\"integrationId\":\"5337f4fd-a258-496c-bf7c-8ada2d770dd6\"}}",
  "type": "info",
  "format": "text"
}
```

Apprise destinations can reformat, wrap, or truncate messages. Its [JSON destination](https://github.com/caronc/apprise/wiki/Notify_Custom_JSON) posts an Apprise-owned JSON envelope and puts the Reaparr JSON string in `message` by default; consumers parse that field again. Use a direct Webhook when the receiver needs Reaparr's envelope as the top-level HTTP JSON. Treat both destination types as trusted because they receive the same event data.

Verified against upstream docs and source: the API accepts a JSON POST with string `body` and `format: text`, and the [built-in JSON plugin](https://github.com/caronc/apprise/blob/master/apprise/plugins/custom_json.py) assigns that body directly to the outgoing `message` before JSON serialization. For implementation acceptance, send both Test and a realistically large `plex_access.server_revoked` payload (many libraries, long Unicode names, quotes, backslashes and nested counts) through a real Apprise API with a saved JSON destination targeting a controlled receiver. Compare `JSON.parse(received.message)` to the direct webhook object. Record the tested versions, largest payload in UTF-8 bytes, and any observed rejection or truncation. Never clip the inner JSON; recommend direct Webhook when the destination cannot preserve it. This plan review did not run a live Apprise instance.

## Implementation order and owner checkpoints

1. **Prove one end-to-end slice first.** Add the integration configuration, bounded dispatcher and both transports using existing command/result and EF conventions. Generate the migration with repo tooling. Wire `notification.test` and `download.completed` first and verify nonblocking handoff, transport parity and the verified output path. Use one catalog for wire names and UI descriptions; this sequencing does not narrow release scope.
2. **Wire the remaining producers below.** Application feature paths are relative to `src/Application/`; project paths such as `Domain/`, `Data/` and `AppHost/` are relative to `src/`. The per-event lists define the wire contract; the matrix defines the producers and verification.
3. **Extend the existing Integrations page.** Start at `src/AppHost/ClientApp/src/pages/settings/integrations.vue` and the related `IntegrationOverview.vue` and `IntegrationDialog.vue`. Keep separate forms, category/child selection, and a Test admission acknowledgment with no delivery-status UI. Next to the relevant subscriptions and in the setup docs, state that Storage Health is observed when saved folders are listed and Sonarr/Radarr health is observed at startup or during a saved connection test. Neither is continuous monitoring. Regenerate the TypeScript API with `bun run generate-api-ts` against a running backend. Document direct Webhook and Apprise examples.

## Event producers and focused regressions

### Shared producer rules

- Observe the winning write or the authoritative result at the producer, not from telemetry, `SaveChanges` interceptors, or a second poll. For two callers that can write the same transition, an existing state gate or a conditional write using the expected prior state must identify the winner. Hand off once for that winner, even if unrelated refresh/cleanup then fails. If the owner does not expose a successful write, return or propagate the small typed outcome needed to identify it. Never infer success from a swallowed exception or a scheduler completion alone.
- Copy immutable facts at the authoritative boundary and call a named method on `INotificationIntegration`. Use existing persisted facts; do not create notification-specific baselines, event envelopes, or attempts. Unknown history does not establish a transition.
- Build one UTC envelope per occurrence. The router resolves destinations in its own short-lived scope and disposes it before HTTP. Snapshot the destination and auth at routing. Before sending, discard waiting items for deleted integrations, changed destinations/credentials, or disabled integrations (except Test); never redirect an old event to replacement settings. Once started, a request may still arrive. Use host lifetime rather than producer cancellation for delivery. Project real display names beside Plex IDs, including pre-delete snapshots.

### 1. Download producers

`PlexDownloads/_BackgroundJobs/DownloadJob/Notifications/DownloadTaskUpdateDispatcher.cs: OnStatusChangedAsync` gates prior status and persists changes before parent rollups. Use its confirmed file writes or the direct owner, never both. Project `DownloadTaskKey` IDs as `downloadTaskId`, `plexServerId` and `plexLibraryId`, join saved display names and `PlexLibrary.Type`, and use file task `FullTitle` as `mediaDisplayName`. Capture status and the resolved phase path at the source. Take `dataTotal`/`dataReceived` from known `DownloadTaskProgress.DataTotal`/`DataReceived`, not a move offset or final file size; `finalBytes` is a separate filesystem measurement. Project `torrentCategory` from the actual saved Arr association before handoff, not the torrent endpoint's fallback. Share this projection across the eight events.

| Event | Start here and implement | Prove in focused tests |
|---|---|---|
| `download.queued` | Trace `Create/CreateDownloadTasksCommandHandler` into its media generators for file rows admitted directly as Queued; use their successful insert results, with the Arr association established by torrent intake where applicable. For existing rows use the fresh admission in `Start/StartDownloadTaskCommand.cs` and `Restart/RestartDownloadTaskCommand.cs`, after the winning write. A paused task passing through Queued to resume, an inserted child that is not yet actionable, and `Queue/DownloadQueue.cs` scanning an already admitted file are not new admissions. | New actionable file and explicit restart each emit once; scan, pause/reschedule and parent rollup emit none; associated vs manual category. |
| `download.started` | Use transfer activation in `PlexDownloads/_BackgroundJobs/DownloadJob/{DashDownloadClient/DashPlexDownloadClient,DirectDownloadClient/DirectPlexDownloadClient}.cs`, which both report `Downloading`. Carry fresh-vs-resume intent from the scheduling action, not a heuristic based on bytes or `Queued`. If a `Downloading` write precedes initialization, publish after activation succeeds, not on the earlier write alone. | Scheduler accepts work that never activates → none; fresh start and fresh restart → Started; partial or zero-byte resume → Resumed only. |
| `download.paused` | Use committed `Paused`/`AutoPaused` and `MovePaused`/`AutoMovePaused` from `Pause/PauseDownloadTaskCommand.cs`, `AutoPause/AutoPauseActiveDownloadsCommand.cs`, and move cancellation handling. Map status to phase and action to mode; capture flushed transfer bytes at the write when known. Silent startup recovery is not an action. | One manual transfer pause and one automatic move pause; duplicate write and recovery remap are silent. |
| `download.resumed` | Preserve resume intent when `StartDownloadTaskCommand` queues a paused file; reopening an automatically paused file explicitly via a user action is still a manual resume. Consume intent only at accepted transfer activation or actual continuation in `MoveDownloadFileFromFileTaskCommand`, after offset validation. If intent must cross Quartz, extend the existing typed job payload. | Manual resume of an auto-paused file reports `manual`; move resume reports `Moving`; bad move offset emits no resume. |
| `download.stopped` | `Stop/StopDownloadTaskCommandHandler.cs` writes `Stopped` via `ResetDownloadTaskProgress` **before** calling the dispatcher. Snapshot phase and measured progress before reset; use the successful explicit-stop write as the only producer and distinguish repeat stop/cancellation inside the job from explicit stop. | A real explicit stop reports pre-reset bytes; repeat stop, delete, internal retry and pause do not emit. |
| `download.finished` | Use the dispatcher's successful `DownloadFinished` write after buffered transfer progress is persisted. Snapshot known bytes and the actual finished transfer output before scheduling the move. Never re-report on recovery or the same status. | The event identifies the transfer output before move; its path and status do not claim final readiness. Duplicate `DownloadFinished` stays silent. |
| `download.completed` | `MoveDownloadFileFromFileTaskCommand` must return the verified actual output path and measured length when available: normal target, in-place rename, retained file in downloads, or already-present validated output. Carry this into `MoveDownloadFileJob.Execute`, through the confirmed `MoveFinished` → `Completed` write before cleanup. Retained-in-downloads is the final output for that branch, not the staging filename. A startup recovery that merely restores `Completed` is not a replay. | For each success branch request contains the actual existing absolute path (including retained or renamed file); cleanup failure does not erase a committed occurrence; a simulated failed `Completed` write emits none. |
| `download.failed` | Use committed transfer failure states from the client/job that decides the attempt can no longer proceed: `ServerUnreachable`, `AuthError`, `StorageError`, `SourceUnavailable`, `DownloadClientError`, `IntegrityError`, generic `Error` → the respective contract codes. Move writes `MoveError` before `MoveDownloadFileJob` decides whether to register another Quartz retry, so use the job's exhausted/no-retry decision, not the intermediate status write. Distinguish scheduled/already-scheduled retry from retry scheduling failure and use committed `MoveError` for the terminal event. Use the interrupted phase from the owner. | Transfer Finished followed by move retries then final failure → one Failed with `phase: move`; transient retry then success → no Failed; no raw error strings. |

### 2 and 6. Library Sync and Inventory producers

`LibrarySyncJobQueue` remains one row per server/library. Keep the existing admission timestamp in the claim, terminal, and cancellation predicates to reject stale database writes. Scheduling alone is not a Started event. No run identity is exposed or propagated.

**Quartz recovery:** use existing cleanup and rescheduling without replaying notifications.

| Event | Start here and implement | Prove in focused tests |
|---|---|---|
| `library_sync.queued` | Publish only when a new queue admission or a terminal-to-queued reset succeeds. | Repeated queue requests and recovery do not emit new admissions. |
| `library_sync.started` | Publish after the job claims processing and starts refreshing the library. | A scheduled job that never starts work does not emit Started. |
| `library_sync.update` | Publish changed counts or totals from the active library's progress; sample existing callbacks at most once per second. | Identical snapshots are silent, and unknown totals are omitted. |
| `library_sync.completed` | Publish only when successful media refresh commits the Completed status. | Offline requeue is silent. |
| `library_sync.failed` | Publish only when terminal failure commits. | Offline requeue and failed status writes are silent. |
| `library_sync.cancelled` | Publish from whichever path commits cancellation against the existing queue row and status. | Competing terminal writes produce only the winning event. |
| `library_inventory.changed` | Publish nonzero logical additions/removals from successful media reconciliation. Use only existing sync evidence for the initial-discovery flag. | Forced rewrites with unchanged membership and failed or incomplete refreshes are silent. |

Map the inventory delta to the exact `created…` / `deleted…` property pair exposed by the corresponding media reconciliation report. Keep progress counts (`received`/`total`), access counts (last successful library snapshot), and inventory deltas distinct.

### 3–5. Plex Access, Connectivity, and Account Health producers

Keep Plex permissions, anonymous connectivity, and credential validation distinct. Reconcile permission events against operational links only after a complete successful Plex response; an authoritative empty set counts, but a failed response does not. Credential cleanup is not permission revocation. A later successful reconciliation can recreate links and report grants. Omit historical fields when existing records do not establish them.

| Event | Start here and implement | Prove in focused tests |
|---|---|---|
| `plex_access.server_granted` | Publish immediately after a successful reconciliation inserts a new account/server link. Do not wait for a separate library refresh. | A later rebuild failure does not suppress a committed grant. |
| `plex_access.server_revoked` | Publish confirmed removal of an account/server link and identify affected libraries from the account's existing access links. Do not publish from 401 cleanup. | Removing one account's access leaves other accounts' access intact. |
| `plex_access.library_granted` | Publish new operational library links after authoritative reconciliation. Recreating a link after credential recovery can report a grant. | Unchanged links do not emit grants. |
| `plex_access.library_revoked` | Publish library membership removals after successful authoritative reconciliation, including removals caused by confirmed server revocation. | Credential rejection by itself does not imply library permission loss. |
| `plex_connectivity.server_offline` | Compare the previous saved connection probe results with the current aggregate; use the last successful probe for `lastSeenAt`. | A failed URL while another works is not an outage. |
| `plex_connectivity.server_online` | Report a transition from known offline to online. Omit duration when the start of the outage is not known. | No event for an unknown prior state. |
| `plex_account.credentials_rejected` | Classify saved-token validation in `RefreshPlexAccountAccessCommand` before permission reconciliation. Publish when prior valid credentials are explicitly rejected and the account is marked invalid, whether a token was revoked or a password change invalidated it; do not infer the cause. | Known valid → explicit 401 emits once; timeout, unknown prior state, repeated rejection and permission cleanup are silent. |
| `plex_account.credentials_restored` | Publish when successful validation changes the saved flag from invalid to valid. The flag alone cannot distinguish first validation from recovery. | Failed validation does not report restoration; later permission-refresh failure does not suppress a committed change. |

### 7–10. Updates, Sonarr, Radarr, and Storage producers

Only saved Sonarr and Radarr tests produce events. Compare conclusive evidence from the immediately previous saved test with the current result. An HTTP reply establishes reachability, a transport failure establishes unreachability, and credential decisions require success or an explicit HTTP 401/403. A changed URL or key resets the saved test, and stale results are ignored.

All eight Sonarr and Radarr health events carry the saved integration's `DisplayName` alongside its UUID. Snapshot it on the accepted result for that specific saved configuration; do not derive it from the URL or provider label.

Folder listing observes configured destination folders. Report available capacity where supported, and omit it when unavailable. Do not persist notification baselines or probe arbitrary paths.

| Event | Start here and implement | Prove in focused tests |
|---|---|---|
| `reaparr_update.available` | Emit for each verified offer from `AppUpdateCheckResult`, including the installed and offered versions and distinct HTTPS release pages in release-note order. Do not use asset URLs or guess tags. | Repeated offers may emit. An offer without release-page metadata carries `[]`. |
| `sonarr.unreachable` | `TestConnectionToSonarrCommandHandler`: typed network failure changes known reachability to unreachable, leaving credentials untouched. | Failure after success emits only `sonarr.unreachable`; cancelled and unsaved tests are silent. |
| `sonarr.reachable` | Same handler: real upstream reply changes known unreachable to reachable. | A 401 after outage can trigger reachability and a separate credential transition. |
| `sonarr.credentials_rejected` | Same handler: upstream 401/403 after prior acceptance; do not match the display error for an empty key. | 401 triggers rejection; empty key, timeout and 5xx do not. |
| `sonarr.credentials_restored` | Same handler: successful saved authenticated test after rejection. | Success after restart restores credentials; late results for changed settings are ignored. |
| `radarr.unreachable` | `TestConnectionToRadarrCommandHandler`: typed network failure changes known reachability to unreachable, leaving credentials untouched. | Failure after success emits only `radarr.unreachable`, never a Sonarr event. |
| `radarr.reachable` | Same handler: real upstream reply changes known unreachable to reachable. | 5xx after outage can mark reachable without restoring credentials. |
| `radarr.credentials_rejected` | Same handler: upstream 401/403 after prior acceptance. | Repeated rejection is silent; unsaved tests change neither axis. |
| `radarr.credentials_restored` | Same handler: successful saved authenticated test after rejection. | Success after restart emits once, scoped to the actual saved Radarr integration. |
| `storage_health.space_low` | Report a current valid reading at or below 10% free. | Repeat readings may emit; unknown capacity is not zero. |
| `storage_health.space_restored` | Keep the catalog entry, but do not infer recovery from a single observation. | A healthy reading alone does not emit restoration. |
| `storage_health.destination_missing` | Report the current check finding the configured directory missing. | Include the saved folder ID and name, not its path. |
| `storage_health.destination_found` | Report the current check finding the configured directory present. | Report capacity only if available. |

### 11–13. Plex management and host producers

Server/library notifications track committed record changes, not permissions. Snapshot display names before deletion, including disabled records. Use `SetServerEnabled` and `SetLibraryEnabled` as mutation owners. For library override removal, `Data/Migrations/20260111123700_Initial.cs` applies `ON DELETE SET NULL` on the library's folder FK; `FolderPaths/Delete/DeleteFolderPathEndpoint` uses `ExecuteDeleteAsync`. Inspect the active migration/snapshot when implementing and publish only from the committed clear.

| Event | Start here and implement | Prove in focused tests |
|---|---|---|
| `plex_server.discovered` | `PlexServers/RefreshAccess/CRUD/AddOrUpdatePlexServersCommand.cs` after its save, using only `PlexServerRapport.Created` and persisted names. | Refresh the same server with changed metadata; no second discovery. |
| `plex_server.enabled` | `PlexServers/SetServerEnabled/SetServerEnabledEndpoint.cs` from committed false → true with server display name. | Same request twice or failed update: one event only for actual transition. |
| `plex_server.disabled` | Same owner from committed true → false; keep separate from server pause or reachability. | Disabling a known-online server emits Disabled, not Offline or Access Revoked. |
| `plex_server.removed` | `PlexServers/Delete/DeletePlexServerEndpoint.cs` already snapshots `serverBefore`; publish on nonzero delete count before unrelated media-overview rebuild. | Existing server removal reports original name; nonexistent and failed delete do not. |
| `plex_library.discovered` | In `PlexLibraries/RefreshLibraryAccess/CRUD/AddOrUpdatePlexLibrariesCommandHandler.cs`, distinguish first entity insert from account-link grants and updates; use saved entity's ID/name, not transient incoming ID. | New library discovered by account A emits once; account B gaining access doesn't re-discover it. |
| `plex_library.enabled` | `PlexLibraries/SetLibraryEnabled/SetLibraryEnabledEndpoint.cs: EnableLibraryAsync` and its outer handler: publish only after the real false → true write, not when a follow-up sync succeeds. | Enable before sync with sync failure still reports one enable. |
| `plex_library.disabled` | Same handler from `DisableLibraryAsync`, after the successful transaction that disables and purges. | One disable event, no inventory mass-removal event from the administrative purge. |
| `plex_library.removed` | `DeletePlexServerEndpoint`: snapshot IDs/names of actual child library records before the parent's cascading delete, within the winning mutation; emit one per child after commit (see `Data/Configurations/PlexServerConfiguration.cs`). Add other existing real entity delete paths only if found. `AddOrUpdatePlexLibraries` removes access links, not the library entity. | Cascading removal includes disabled dependents once; losing all account links without record deletion emits no Removed. |
| `plex_library.default_destination_changed` | `SetDefaultDestination/SetPlexLibraryDefaultDestinationByIdEndpoint.cs` captures old override and commits a different compatible folder ID; include library name and require the write to match the old value. In `DeleteFolderPathEndpoint`, snapshot affected dependent libraries and publish old ID only if the FK actually cleared the override when deletion committed; include new ID only for an actual replacement. | Old → new includes both; same-folder no-op includes no event; deleting the referenced folder yields old ID only. |
| `instance.ready` | `AppHost/Boot.cs` application-started branch after notification configuration can be read, once per host run. Use the host runtime version and a generated run UUID; don't wait for Arr post-start checks. | Ready has one run ID, fires once, and does not depend on Arr check result. |
| `instance.shutdown_started` | In `AppHost/Boot.cs`, hand off once from the existing host stopping callback; set `fatal_error` before `TerminateApplication()` triggers `StopApplication()`. Use the same run ID as Ready. Don't wait for HTTP, configuration lookup or pending sends; don't extend the host lifetime. | Concurrent stop paths hand off once; known fatal reason is captured; a permanently blocked receiver cannot delay host shutdown. |

### Test send (not a catalog subscription)

| Event | Start here and implement | Prove in focused tests |
|---|---|---|
| `notification.test` | Authorize the selected saved integration and attempt nonblocking ingress admission. Bypass subscriptions and enabled state for Test only. Return 202 on admission or 503 if ingress is full or closed. | Disabled integration can be tested; only it is targeted; a blocked receiver cannot delay acknowledgment; no outcome is stored. |

## Acceptance and verification

- **Contract:** table-driven serializer cases cover every listed event and its complete property list, optional omissions, ID and display-name pairs, exact download status strings, phase-specific paths, UTC and absence of credentials/raw errors. Only Completed guarantees a verified final output at emission. Confirm that parsing Apprise `body` produces exactly the same envelope as direct Webhook delivery.
- **Triggers:** verify winning lifecycle changes, scoped permissions, progress sampling, logical inventory changes, and repeated on-demand storage observations. Assert library sync and inventory events contain no run identifier.
- **Delivery:** use a fake clock to prove independent one-second start spacing, no overlap per integration, and FIFO order for accepted sends. Fill ingress and a destination lane; assert drop-new without waiting, bounded pending/active work, and delivery to a healthy lane with capacity. Verify Test 202/503 and no shutdown drain. At a controlled same-host receiver, set a cookie on the first integration and verify the second never sends it and receives only its own configured auth. Check no retries, redirects or stored outcomes, and run the Apprise payload checks above.
- **Backend checks:** after implementation, run `dotnet-test-mcp` against the changed classes, including the relevant `DownloadTaskUpdateDispatcher.*.UnitTests.cs`, `LibrarySyncJobCompletion.UnitTests.cs`, saved Sonarr/Radarr connection test classes, and `Boot.UnitTests.cs`. Cover capacity thresholds, unsupported/unmounted filesystems, and nonblocking fan-out with focused tests. Run changed-file diagnostics, scoped InspectCode for C# and CodeScene for changed production files.
- **Frontend checks:** in `src/AppHost/ClientApp`, run `bun run typecheck` and `bun run unit-test -- <spec-path>` for the focused spec. Verify separate categories and forms, a mixed category selection, remaining capacity where known, and a Test acknowledgment without result history. Smoke against controlled Webhook and Apprise test receivers; confirm Completed names an existing output at the time it fires.
- **Scope boundaries:** no application-wide automation engine, scheduler health probes, delivery persistence, or qBittorrent schema changes. If an event producer cannot supply required data truthfully, report the provenance gap rather than fabricating values. No commits or pushes as part of this plan review.

## Direct cleanup checkpoint — 2026-11-29

The earlier generic file-disposition ledger did not establish a substantive review. The resumed pass reads the frozen unstaged diff (`/tmp/actual-cleanup.diff`) and divides implementation ownership across transport/API, frontend, library/server reconciliation, and download/host/shared contracts.

Concrete corrections: restore music metadata failure handling and music-tree progress errors; restore default-first folder ordering; remove duplicate server telemetry; remove default interface implementations that discard resume intent; remove the redundant error-status forwarding overload while retaining explicit non-cancellable terminal persistence; restore output-file content/name assertions; consume notification shutdown results.

Verification checkpoint: run focused download/host/music/server tests, the notification and folder-overview component specs, frontend typechecking, changed-file diagnostics, scoped C# inspection, and production Code Health review. Deploy the verified worktree with `reaparr-dev-deploy`, then check the actual integration UI and transport-specific test deliveries. Record results only after completion; do not equate inspection coverage with edits or claim that every file needed a change.


## Approved category API refactor — 2026-11-29

- Keep one partial notification integration interface and dispatcher, split into matching files for all thirteen event categories; separate delivery/testing and shared transport mechanics.
- Replace caller-facing tracking records with minimal operation-specific native scalar arguments. Necessary structured collections use named scalar tuples. Derive fixed event values internally; preserve the external JSON contract.
- Prefer the owning ID and occurrence-specific values. Tracking owns notification-only identity/name retrieval, awaited before admission. Preserve required pre-deletion and callback snapshots without blocking callback threads or deferring identity lookup until delivery.
- Keep admission outcomes (`bool` or `Task<bool>`), best-effort isolation, and necessary internal transport types. Migrate every affected caller/test and remove obsolete projections and input records without compatibility overloads.
- Generalize these rules in `.skillshare/skills/reaparr-backend/SKILL.md`. Verify focused category/producer contracts and diagnostics after the complete migration; no commits.


## Approved endpoint-owned testing revision — 2026-11-29

This supersedes the queued Test operation above. Keep all four existing Webhook/Apprise Connection and saved-ID Test endpoints and routes. Test and Check use a per-call RestSharp client, independent of the notification dispatcher.

Connection endpoints require the destination URL and, for Apprise, the config ID. They send only the supplied settings without looking up a saved integration. Saved Test endpoints use their existing route ID and send using saved settings, including for disabled integrations. Preserve the `notification.test` envelope, Apprise wrapping, authentication, destination validation, and outbound HTTP safety controls. Store destination URLs and header values in plaintext; the unreleased protected schema needs no compatibility path.

All four endpoints await a real HTTP result for at most ten seconds: 200 when accepted, 502 for network/upstream rejection, 504 for deadline expiry; request cancellation remains cancellation. No queue acknowledgment, retries, subscriptions, enabled-state gate or stored outcome. Migrate frontend request types, success/error presentation and affected tests, then verify direct HTTP behavior and normal notification queues independently.


## User-action echo removal — 2026-11-29

This event relevance review supersedes the earlier broad catalog. Notifications report background execution/results or externally observed changes, not acknowledgments of actions the user just performed. No generic replacement “changed” events are added.

| Category | Keep | Remove or narrow |
|---|---|---|
| Downloads | actual started, transfer finished, completed, failed | remove queued/stopped; paused/resumed only for automatic control, never manual actions |
| Library Sync | actual started, progress, completed, failed | remove queued/cancelled |
| Plex Access | server/library granted/revoked | retained: externally discovered permissions, not local settings |
| Plex Connectivity | offline/online | retained: observed reachability |
| Plex Account Health | credentials rejected/restored | retained: validation outcomes, not editing credentials |
| Library Inventory | inventory changed | retained: observed content deltas |
| Plex Server Management | discovered | remove enabled/disabled/removed |
| Plex Library Management | discovered | remove enabled/disabled/removed/default destination changed |
| Sonarr and Radarr | unreachable/reachable/credentials rejected/restored | retained: observed integration health |
| Storage Health | destination missing/found/space low/restored | retained: observed filesystem health |
| Reaparr Updates | update available | retained: discovered version availability |
| Reaparr Lifecycle | ready/shutdown started | retained: actual host lifecycle, including external stop/fatal termination |

Remove obsolete methods, producers and notification-only queries/dependencies. Existing saved subscriptions to retired event names are filtered from read DTOs and disappear on the next save; they never produce deliveries. Keep existing domain operations, UI refreshes, telemetry and business-state assertions unchanged. Verify retained automatic control signals and that manual actions cannot emit them.

## Current producer reimplementation checklist

The category-specific `INotificationIntegration` and `NotificationDispatcher` partials, event catalog, persistence, and direct test endpoints remain. `ApplicationModule.Load` registers the dispatcher singleton, but registration and catalog membership do not start it or produce events. Use the existing business owners below. **User-action echo removal** governs eligibility: no queue admission, manual pause/resume/stop, sync cancellation, or administrative edit hooks. Keep `DownloadStatus` and failure `reason`; do not restore `phase`, notification-only baselines, or sync run IDs. Treat the current external envelope and endpoint-owned testing revision as the baseline, not the older queued-Test instructions.

### Runtime gate — restore first

- [`Boot`](../src/AppHost/Boot.cs): inject the existing `INotificationIntegration` singleton. Call `SetupAsync` once in `StartAsync` before recovery/queue kicks or background jobs can publish. Use the existing setup result handling; do not add a hosted service. Publish `instance.ready` at the start of `OnStartedAsync`, before post-start maintenance and Arr checks. Dispatcher owns process/build metadata.
- `Boot.TerminateApplication`: capture the known fatal reason before `StopApplication`. `OnStopping`: hand off `instance.shutdown_started` once. `StopCoreAsync`: call `StopAsync` after the shutdown handoff; do not drain or wait for HTTP. `OnStopped` is too late. In `Boot.UnitTests.cs`, cover successful start, failed startup/no Ready, graceful/fatal stop, and exactly-once lifecycle. Prove a normal background event reaches a receiver after Boot setup; the direct Test routes bypass the router and cannot prove this.

### Downloads — restore six file-task events

| Events | Exact owner and required handoff |
|---|---|
| `download.started`, automatic `download.resumed` (transfer) | [`DirectPlexDownloadClient.Start`](../src/Application/PlexDownloads/_BackgroundJobs/DownloadJob/DirectDownloadClient/DirectPlexDownloadClient.cs) enters `DownloadAttemptAsync` inside its retry pipeline; [`DashPlexDownloadClient.Start`](../src/Application/PlexDownloads/_BackgroundJobs/DownloadJob/DashDownloadClient/DashPlexDownloadClient.cs) starts the DASH runner after preparing its actual output. Both write `Downloading` before startup is proven; use an actual activation signal (extend the existing client/runner callback if needed), intersect it with the accepted file-task status, and emit once per activation, not once per retry. Carry intent from [`DownloadQueue.ScheduleDownloadWithCooldownAsync`](../src/Application/PlexDownloads/Queue/DownloadQueue.cs) and [`StartDownloadTaskCommandHandler.ExecuteAsync`](../src/Application/PlexDownloads/Start/StartDownloadTaskCommand.cs) through `DownloadTaskScheduler.StartDownloadTaskJob` / `DownloadJobPayload` and `DownloadJob.Execute`. A user resuming an auto-paused task is still manual; do not derive intent from bytes, `Queued`, or a prior auto-paused state alone. |
| Automatic `download.paused` and `download.resumed` (move) | [`AutoPauseActiveDownloadsCommandHandler.ExecuteAsync`](../src/Application/PlexDownloads/AutoPause/AutoPauseActiveDownloadsCommand.cs) delegates to [`PauseDownloadTaskCommandHandler.ExecuteAsync`](../src/Application/PlexDownloads/Pause/PauseDownloadTaskCommand.cs) with `AutoPause: true`. Publish pause once from the winning `AutoPaused`/`AutoMovePaused` write in the [file-status dispatcher](../src/Application/PlexDownloads/_BackgroundJobs/DownloadJob/Notifications/DownloadTaskUpdateDispatcher.cs), not from the command's success return or the runner's generic cancellation callback. For auto-resume, carry intent through the existing move queue/scheduler; in [`MoveDownloadFileFromFileTaskCommandHandler.ExecuteAsync`](../src/Application/PlexDownloads/_BackgroundJobs/MoveDownloadFileJob/Commands/MoveDownloadFileFromFileTaskCommand.cs), require the offset checks and actual resumed copy in `MoveWithResumeAsync`, not just the preceding `Moving` write. Recovery-only rewrites, manual commands, and bad offsets remain silent. |
| `download.finished` | Use the winning `DownloadFinished` branch of `DownloadTaskUpdateDispatcher.OnStatusChangedAsync`: publish after buffered progress/status persistence, before parent rollups. Direct's `ProcessDownloadCompletedAsync` and `ReconcileMissingCompletionCallbackAsync`, and DASH's `HandleDownloadCompleted`, already validate the transfer output before reporting completion; carry their actual output path and known bytes to the single hook. Do not duplicate the event in `DownloadJobListener.JobWasExecuted`, which only advances the queues. |
| `download.completed` | `MoveDownloadFileFromFileTaskCommandHandler.ExecuteAsync` currently returns a bare `Result`; return verified final path and measured length from normal copy, in-place rename, retained download, and validated existing-output branches. [`MoveDownloadFileJob.Execute`](../src/Application/PlexDownloads/_BackgroundJobs/MoveDownloadFileJob/MoveDownloadFileJob.cs) owns `MoveFinished → Completed`: publish only after the confirmed winning status write, before `CleanUpDownloadTaskFoldersCommand`. Expose the accepted-write result from the existing status owner (today it returns `Task` and contains errors); do not infer persistence from having awaited it. |
| `download.failed` | [`DownloadJob.Execute`](../src/Application/PlexDownloads/_BackgroundJobs/DownloadJob/DownloadJob.cs) has preflight/client-selection and final client-failure paths; the clients also write classified terminal states. Join them at one confirmed file-status handoff per terminal attempt, after Direct's internal retry pipeline resolves. Keep existing classification and `reason`, not raw errors. Move failure belongs to `MoveDownloadFileJob.Execute` after its `MaxRetryCount` / retry-trigger registration decision and a confirmed `MoveError`; a scheduled or already-present retry is silent. Do not classify user cancellation or successful cleanup as failure. |

Verify through existing Direct/DASH client, `DownloadTaskUpdateDispatcher.*`, and `MoveDownloadFileJob`/`.Retry` tests: manual versus automatic, retry versus terminal, duplicate statuses, missing/failed write, all final output branches, and parent rollups remaining silent. A normal `download.completed` must reach both transports with the real absolute final path; do not substitute a direct Test request.

### Library sync and inventory

- [`LibrarySyncJob.Execute`](../src/Application/PlexLibraries/_BackgroundJobs/LibrarySync/LibrarySyncJob.cs): publish Started after `UpdateQueueItemAsync(Processing, requireEnabledServer: true)` returns one and just before sending `RefreshLibraryMediaCommand`. Publish Completed/Failed at `persisted == true` for those two statuses before SignalR cleanup. The scheduler claim and terminal writes currently share server/library/status predicates; carry existing queue admission identity through internal guards to exclude a stale firing from writing a re-queued row. Do not expose that identity on the wire. Offline/504 requeue, cancellation, disabled owners, failed claims and unsuccessful terminal writes are silent.
- [`LibrarySyncProgressStore.UpdateItemAsync` / `SendProgressUpdateAsync`](../src/Application/PlexLibraries/LibrarySync/SyncStore/LibrarySyncProgressStore.cs): publish immutable changed count/total snapshots for the current active execution, at most once per second. Keep the UI stream unchanged; `StartAsync` initialization and `UpdateErrorAsync` are not progress events. Clear notification sampling state when the run terminates; omit unknown totals and derived values rather than serializing negative sentinels.
- [`RefreshLibraryMediaCommandHandler.PersistLibraryMediaAsync`](../src/Application/PlexLibraries/RefreshLibraryMedia/RefreshLibraryMediaCommand.cs) dispatches by family. Restore `library_inventory.changed` in the successful reconciliation path of each `RefreshPlex{Movie,TvShow,Music,Photo,OtherVideo}LibraryCommandHandler.ExecuteAsync` under `src/Application/PlexLibraries/RefreshLibraryMedia/ByType/`, using its `SyncPlex{Movies,TvShows,Music,Photos,OtherVideos}Command` result under `CRUD/`. Preserve logical membership delta at reconciliation: for example [`SyncPlexMoviesCommandHandler.ReconcileMovies`](../src/Application/PlexLibraries/RefreshLibraryMedia/CRUD/SyncPlexMoviesCommand.cs) currently reports every physical delete/reinsert on force refresh. Compare source identity sets before that rewrite; never feed counts from the progress store or database optimization reports. Use prior successful sync evidence for initial discovery and require accepted family reconciliation, including the photo catalog transaction.

Verify `LibrarySyncJobCompletion`, progress-store tests, and the existing family refresh/reconciliation tests: failed/no-op/stale writes silent, changed totals sampled, and forced rewrites of identical membership silent.

### Plex access, health, and discovery

| Events | Exact owner and required handoff |
|---|---|
| `plex_server.discovered` — existing | [`AddOrUpdatePlexServersCommandHandler.ExecuteAsync`](../src/Application/PlexServers/RefreshAccess/CRUD/AddOrUpdatePlexServersCommand.cs) already calls `TrackPlexServerDiscovered` after `SaveChangesAsync`, using `rapport.Created`. Keep one producer; verify the ID comes from the saved entity and repeated metadata updates stay silent. |
| `plex_connectivity.server_online` / `server_offline` — existing | [`CheckAllConnectionsStatusByPlexServerHandler.ExecuteAsync`](../src/Application/PlexServerConnection/_BackgroundJobs/CheckAllConnectionsStatusByPlexServerJob/Commands/CheckAllConnectionsStatusByPlexServerCommand.cs) already compares the prior probes with the reconciled current aggregate and calls the sink. Keep that owner; place external admission before the unrelated SignalR refresh so refresh failure cannot suppress a confirmed transition. A failed URL while another works, unknown prior state, cancellation, and all probed connections removed remain silent. Do not add a second producer to `ServerOnlineStatusChangedHandler` or the single-connection probe. |
| `plex_account.credentials_rejected` / `credentials_restored` — missing | [`RefreshPlexAccountAccessCommandHandler.ExecuteAsync`](../src/Application/PlexAccounts/_BackgroundJobs/RefreshPlexAccountAccessJob/Commands/RefreshPlexAccountAccessCommand.cs): capture prior saved validation state, then publish after the winning `IsValidated` write, before 401 cleanup or subsequent server/library refresh. Rejection requires known valid → explicit upstream 401. Restoration requires a persisted false → true change; the flag alone cannot distinguish first validation from recovery. Never emit on timeouts or credential edits. Capture no credentials. |
| `plex_access.server_granted` / `server_revoked` — missing | [`RefreshPlexServerAccessCommandHandler.ExecuteAsync`](../src/Application/PlexServers/RefreshAccess/RefreshPlexServerAccessCommand.cs) owns the authoritative server response; [`AddOrUpdatePlexAccountServersCommandHandler.ExecuteAsync`](../src/Application/PlexServers/RefreshAccess/CRUD/AddOrUpdatePlexAccountServersCommand.cs) owns link inserts and missing-link deletes. Emit grants after saving newly inserted links and revocations after confirmed deletions, before unrelated rebuild/refresh. The authoritative empty response and 401 currently share `RemovePlexAccess`; distinguish them at the caller before admitting any event. Do not treat filtered/missing tokens or unresolved server identities as proof of loss. Snapshot this account's known lost libraries before cleanup; omit grant library details unless confirmed from the same observation. |
| `plex_access.library_granted` / `library_revoked` — missing | [`RefreshLibraryAccessHandler.ExecuteAsync` / `RefreshLibrary`](../src/Application/PlexLibraries/RefreshLibraryAccess/RefreshLibraryAccessCommandHandler.cs) must preserve successful per-server response identity, including confirmed empty; today it converts empty to failure and flattens successful libraries, so the reconciliation cannot distinguish empty from unobserved. [`AddOrUpdatePlexLibrariesCommandHandler.ExecuteAsync`](../src/Application/PlexLibraries/RefreshLibraryAccess/CRUD/AddOrUpdatePlexLibrariesCommandHandler.cs) owns new account/library links at the final save, and missing-link deletions at `ExecuteDeleteAsync`; snapshot names/counts and publish at the respective winning writes, before later work can mask the result. Confirmed server loss also deletes account/library links in `RefreshPlexAccountAccessCommandHandler.ExecuteAsync` and in the authoritative-empty server path; cover those writes once without emitting from 401 cleanup. Do not emit from admin deletion, disabling, or incomplete responses. |
| `plex_library.discovered` — missing | `AddOrUpdatePlexLibrariesCommandHandler.ExecuteAsync`: publish from `newPlexLibraries` after its **first** save (entity insert), not after account-link reconciliation or sync admission. Same library discovered by another account is a possible grant, not another discovery. |

Verify with `RefreshPlexAccountAccessCommand`, `RefreshPlexServerAccessCommand`, `AddOrUpdatePlexLibrariesCommand`/batching, and `CheckAllConnectionsStatusByPlexServerCommand` unit tests. Cover authoritative empty vs. failed response, permission loss vs. 401 cleanup, another account retaining access, and a follow-up failure after the business write committed. Use existing access history and sync facts only; do not invent a discovery baseline when history is absent.

### Arr health, updates, and storage

| Events | Exact owner and evidence |
|---|---|
| `sonarr.*`, `radarr.*` health | [`TestConnectionToSonarrCommandHandler.ExecuteAsync`](../src/Application/Integrations/Sonarr/TestConnection/TestConnectionToSonarrCommand.cs) and [`TestConnectionToRadarrCommandHandler.ExecuteAsync`](../src/Application/Integrations/Radarr/TestConnection/TestConnectionToRadarrCommand.cs): capture prior saved `LastConnectionTest*`, compare against the current probe, and publish only after the accepted saved-result write. Guard against late results for changed URL/key or superseded probes. [`NotifyArrAppsOnStartupCommandHandler.TestSonarrAsync` / `TestRadarrAsync`](../src/Application/Integrations/General/NotifyArrAppsOnStartupCommand.cs) already use these owners; no second hook there, in the endpoints, or in download-client tests. A real HTTP reply proves reachability, a typed transport failure can prove unreachability, and authenticated success or explicit 401/403 proves the credential axis. No events for drafts/overrides, cancellation, or unclassified failures. The single persisted snapshot can lose evidence for either axis; omit an unprovable transition rather than adding state or guessing. |
| `reaparr_update.available` | [`CheckForUpdateJob.Execute`](../src/Application/Update/_BackgroundJobs/CheckForUpdateJob/CheckForUpdateJob.cs), on an accepted newer offer before the existing SignalR refresh. Keep the shared query and manual `CheckForUpdateEndpoint` silent. The [Docker fallback in `CheckForUpdatesCommandHandler.ExecuteAsync`](../src/Application/Update/_BackgroundJobs/CheckForUpdateJob/Commands/CheckForUpdatesCommand.cs) currently marks its channel's latest release available without comparing versions; require an actual newer offer before publishing. Use distinct HTTPS `ReleaseNote.ReleaseUrl` pages in order, not assets; do not guess missing URLs. |
| `storage_health.destination_missing`, `destination_found`, `space_low` | [`GetAllFolderPathsEndpoint.HandleAsync`](../src/Application/FolderPaths/GetAll/GetAllFolderPathsEndpoint.cs), after successful enrichment of saved folders. [`EnrichFolderPathDirectoryStatsCommandHandler.ExecuteAsync`](../src/Application/FolderPaths/_Shared/EnrichFolderPathDirectoryStatsCommand.cs) is the observation seam: expose directory existence there and reuse the same response-only capacity readings. Do not emit from enrichment itself; its other callers are not list observations. Capacity read failure does not prove absence; percent requires a positive total, low is at or below 10%, and valid repeated observations may emit. **Leave `space_restored` unwired** without existing authoritative prior-low evidence. |

Test the saved Sonarr/Radarr command classes, `CheckForUpdatesCommand` and `CheckForUpdateJob`, and the folder-list/enrichment tests. Include stale or inconclusive probes, equal/older update versions, missing directories, unsupported capacity, and repeat storage reads.

### Direct Test and Check are not background producers

Keep the saved-ID `TestAppriseIntegrationEndpoint` and `TestWebhookIntegrationEndpoint`, and draft `CheckAppriseConnectionEndpoint` and `CheckWebhookConnectionEndpoint`, on their existing direct send paths. Do not restore queued Test or add a second publish alongside the HTTP request.

### Implementation checkpoints

1. Wire Boot and verify a surviving producer (`plex_server.discovered` or Plex connectivity) reaches a configured destination through the background router. This separates lifecycle wiring problems from missing event calls.
2. Restore `download.completed` end to end with the verified final output path on both transports. Then restore the remaining download and sync/inventory hooks at the same ownership boundaries, without changing existing UI status or telemetry behavior.
3. Restore Plex permission/account/discovery hooks, saved Arr health, updates, and storage. For each, test the winning business transition and at least one non-event path, then verify routing with matching and nonmatching subscription settings. Use scoped `dotnet-test-mcp` runs for the named test classes, followed by the controlled receiver smoke checks. A catalog entry or direct Test success alone does not close any background-event checkpoint.
