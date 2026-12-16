# TODO

- [x] Check enabled, configured Apprise and Webhook destinations at startup. The integration list reads the last startup result for the current configuration without sending requests. HEAD checks reachability, not delivery; use the manual test to send a notification.

## Plex access refresh: live verification and remaining edge cases

Verify that an existing Plex account gaining access to a new server needs only one **Refresh account access** action. The server should appear as checking until a probe completes, and its accessible libraries should start syncing without opening server settings. This applies to single-account, all-account and scheduled refresh.

### Reproduction and evidence

1. Use an existing enabled account. Grant it access to an enabled, reachable server that Reaparr has not seen before. Do not create a new account: creation already triggers inspection.
2. Refresh account access before the next periodic connection check. Open the access report and server drawer. The server is discovered but appears offline and has no libraries queued.
3. In server settings, check connections. The server becomes online, but libraries are still missing. Refresh server access separately and the libraries are discovered and queued.

Observed on `Reaparr-Dev-TEST`, Unraid Seq, 2026-12-15 UTC. Filter by `AppRunId = '4b5b75ffc8a341a69cd7c77f815bfcfa'`. The example was Plex-Demo (server 48). Use the trace IDs below; do not rely on the server ID being the same in another database.

| UTC | Request and trace | Evidence |
| --- | --- | --- |
| 16:41:47.514–47.519 | `/api/PlexAccount/refresh/0` · `c0c0557d30446fe2ba91ca56dc9dec05` | Server discovery succeeded. Library lookup began at .518 and failed at .519 with “no online connections available”. A second account hit the same failure at 16:41:48.223. |
| 16:42:44.044 | `/api/PlexServerConnection/check/by-server/48` · `12df084882926934baee03ee102b6b31` | Manual probing produced the online event. It did not discover the missing libraries. |
| 16:43:15.706–15.713 | `/api/PlexServer/48/refresh-access` · `f2b3942f87d9dcc60e7822270727ab42` | Five libraries granted and admitted for sync. Movies, TV, music, photos and other videos (IDs 319–323) all completed by 16:44:38.197. |

### Original gap 1: discovery did not start inspection

- `src/Application/PlexServers/RefreshAccess/CRUD/AddOrUpdatePlexServersCommand.cs` persists server and connection rows and returns created IDs. `RefreshPlexServerAccessCommand.cs` checks for failure, saves account/server links and sends refresh notifications, but does not arrange an initial probe.
- `RefreshPlexAccountAccessCommand.cs` proceeds directly to `RefreshLibraryAccessCommand`. `GetLibrarySectionsCommandHandler` calls `ChoosePlexServerConnection` before making a Plex request. `PlexServerConnection.IsOnline` treats a missing `LatestConnectionStatus` as false. `DbContextExtensions.PlexServerConnection.cs` therefore generates a local 504 when none has a successful status. This is not a timeout returned by Plex. Seq confirms the selection failure, not the contents of every status row.
- `GET /api/PlexServerConnection` reads stored statuses. Repeating that request or clearing the frontend cache cannot perform a probe. Compare `CreatePlexAccountEndpoint` → `InspectAllPlexServersByAccountIdCommand` → `QueueInspectPlexServerJobCommand` → `InspectPlexServerJob` for the working creation path.
- After the account links and credentials are committed, schedule targeted inspection for enabled newly discovered or newly granted servers without a usable connection. Include an existing server whose connection set has changed and needs an initial check. Avoid rechecking every known offline server on every refresh. Keep network work outside database transactions and avoid blocking the manual refresh budget. Deduplicate by server across concurrent requests, multiple accounts and active jobs; verify how the scheduler handles batched payloads.

### Original gap 2: coming online only resumed existing work

- `ServerOnlineStatusChangedNotification.cs` checks the download queue and resets failed library sync jobs. A server with no discovered libraries has nothing to resume. `BackgroundJobsSetup.cs` schedules connection checks every 10 minutes, library updates every 3 hours and account refresh every 6 hours. These should be fallbacks, not the onboarding path.
- After the first successful probe, reconcile missing library access for **each eligible account**. `InspectPlexServerJob.RefreshAndSyncLibraries` currently picks the first account, which may have a different set of shares. Handle a first probe that fails and a later successful manual or periodic probe without requiring another access refresh. Do not recursively queue inspection from the online event raised by that same inspection.
- Use the existing library access reconciliation and queue admission logic. `AddOrUpdatePlexLibrariesCommandHandler` already queues new/changed libraries; avoid duplicate admission or forcing a full resync of existing libraries. Respect disabled servers/accounts/libraries, access revoked while a job is pending and existing cancellation rules. A failed probe must not erase prior access.
- Distinguish **unchecked/checking** from **checked and offline**, **online**, and **disabled**. Do not mark an untested endpoint reachable. Check the access report, server drawer, connection store and server settings. Notify open clients after probe and reconciliation so they update without reloading. Preserve real names, masked names and aliases in all states.

### Implemented and verified

- [x] Targeted inspection and online recovery are implemented. The hosted existing-account test verifies one inspection, persisted access, one completed library sync and three movies. UI tests cover checking, offline, disabled and online states.
- [x] In smoke testing, server 27 had 18 libraries admitted and scheduled. Later single-account and all-account refreshes preserved existing grants, including both accounts' five Plex-Demo libraries. This was not a fresh share grant.
- [x] SQLite wait accounting was fixed separately in [#762](https://github.com/Reaparr/Reaparr/issues/762). During the later smoke run, 73 timeout events came from the scheduled connection check and four from server inspection, not the manual refresh requests.

### Still to verify with controlled Plex shares

- [ ] Grant a previously unseen server to an existing account. Verify a single refresh, checking → online in an already open client, correct links and one completed sync per eligible library without manual intervention. Repeat through all-account and scheduled refresh.
- [ ] Grant different libraries on the same server to two accounts. Repeat refresh during inspection and after completion; check for one inspection and no duplicate syncs. Revoke one grant during inspection and verify that it cannot be restored by a late response.
- [ ] Make the first probe fail, retain existing access, then restore connectivity. Verify automatic recovery on a later successful probe, including zero libraries and disabled accounts. Correlate admission, scheduling and completion separately in Unraid Seq.
