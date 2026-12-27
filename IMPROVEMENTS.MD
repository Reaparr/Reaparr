# Denied improvement proposals

This file records proposals explicitly denied by the user. Check it before presenting new improvement proposals. Match the underlying problem and proposed fix, even if the title or file location has changed. Reconsider a denied proposal only when the user explicitly asks.

Deferred proposals, requests for details, and unanswered questions do not belong here.

## I01 — 2026-10-18 — Preserve legacy genres during schema upgrade

- **Problem:** The TEMP migration drops legacy genres and library links before creating replacement tables, without copying the saved data.
- **Proposed fix:** Add deterministic preservation/backfill SQL to keep genres and library/movie/show relationships through the upgrade.
- **Affected code:** `src/Data/Migrations/20261014090024_TEMP.cs`; migration regression tests.
- **Reason:** Not provided.

## I02 — 2026-10-18 — Reject incomplete Plex media snapshots

- **Problem:** Missing totals or incomplete successful pages can become an authoritative empty/partial inventory and trigger destructive reconciliation.
- **Proposed fix:** Validate containers, totals, and completeness at ingestion while continuing to accept confirmed-empty snapshots.
- **Affected code:** `PlexLibraryMediaApi`; `GetAllMediaByTypeFromPlexApiCommandHandler`; library refresh regression tests.
- **Reason:** Not provided.

## I03 — 2026-10-18 — Make media reconciliation atomic

- **Problem:** Cancellation or write failure between destructive deletes and replacement writes can leave partially synchronized media.
- **Proposed fix:** Use the existing transaction infrastructure for complete movie/TV/music/other-video reconciliation, including related data, streams, relationships, and metrics.
- **Affected code:** `src/Application/PlexLibraries/RefreshLibraryMedia/CRUD/`; participating reconciliation helpers and tests.
- **Reason:** Not provided.

## I07 — 2026-10-18 — Make legacy integration import replay-safe

- **Problem:** Database import commits before legacy settings are cleared on disk, so an interruption or settings-write failure can cause duplicate import conflicts on restart.
- **Proposed fix:** Recognize already-imported sources, preserve their identities/keys, and finish settings cleanup without overwriting unrelated integrations.
- **Affected code:** `MigrateLegacyArrSettingsCommandHandler`; integration migration regression tests.
- **Reason:** Not provided.

## I08 — 2026-10-18 — Keep setup unfinished when its final save fails

- **Problem:** Setup continues global initialization and navigates home even when its final settings save fails.
- **Proposed fix:** Gate completion/navigation on save success and retain a visible retryable setup state on failure.
- **Affected code:** `src/AppHost/ClientApp/src/pages/setup/index.vue`; settings/setup regression tests.
- **Reason:** Not provided.

## I11 — 2026-10-18 — Preserve existing files during replacement moves

- **Problem:** A fresh replacement move deletes an existing destination before the new copy succeeds, so a failed or cancelled copy can destroy a previously good file.
- **Proposed fix:** Copy to a task-specific destination staging file and replace the old destination only after successful validation, preserving pause/resume and keep-in-downloads behavior.
- **Affected code:** `MoveDownloadFileFromFileTaskCommandHandler`; `MoveFileWithResumeCommandHandler`; replacement-move regression tests.
- **Reason:** Not provided.

## I12 — 2026-10-18 — Give generated multipart filenames distinct part names

- **Problem:** Parts with identical release metadata can receive the same generated filename and share download and destination paths.
- **Proposed fix:** Add deterministic part suffixes for generated multipart movie/TV filenames used by newly generated and restarted tasks, preserving valid original and single-part filenames.
- **Affected code:** `BasePlexMediaDataMapper`; movie/TV download-task generation and restart mapping; filename/path regression tests.
- **Reason:** Not provided.
- **Narrow exception subsequently approved:** As part of I13, the user explicitly approved collision-safe generated names for multipart TV episode tasks only, including consistent restart naming. The broader movie naming proposal remains denied.

## I15 — 2026-10-18 — Record completed DASH output size before moving

- **Problem:** A successful DASH download can retain a zero byte total, causing the later move of its nonempty output to fail.
- **Proposed fix:** Read the completed DASH output size and persist accurate total/received bytes before announcing DownloadFinished, with normal failure handling for unavailable output.
- **Affected code:** `DashPlexDownloadClient.HandleDownloadCompleted`; DASH completion-to-move regression tests.
- **Reason:** Not provided.

## I24 — 2026-10-18 — Ignore outdated Movie/TV comparison scopes in overview badges

- **Problem:** Movie/TV overview state projection can use completed scopes from libraries marked outdated and display stale ownership or upgrade badges.
- **Proposed fix:** Use existing current-library scope helpers in all four Movie/TV projection handlers, reset incoming states before early returns, and preserve current multi-library and Pending behavior.
- **Affected code:** `src/Application/PlexLibraries/Comparison/State/ApplyRemoteMovieComparisonStateCommand.cs`; owned Movie and remote/owned TV counterparts.
- **Reason:** Not provided.

## I42 — 2026-10-19 — Reject packaging output that equals its publish input

- **Problem:** Choosing the publish directory as the packaging artifact directory lets cleanup delete the files that packaging is about to consume.
- **Proposed fix:** Reject normalized artifact/publish directory equality before publishing or cleanup while preserving ordinary packaging paths.
- **Affected code:** `tools/Build/Workflows/DesktopPackageWorkflow.cs`; `tools/Build/_Shared/BuildPaths.cs`; packaging regression tests.
- **Reason:** Not provided.

## I48 — 2026-10-19 — Report failed automatic settings saves

- **Problem:** Generic settings autosave ignores failed response results, leaving local edits apparently saved until a reload restores the previous server values.
- **Proposed fix:** Inspect autosave results and show the existing error notification while preserving local edits, debounce behavior, and later user-triggered saves; no automatic retry or rollback.
- **Affected code:** `src/AppHost/ClientApp/src/store/settingsStore.ts`; autosave and browser regression tests.
- **Reason:** Not provided.

## I74 — 2026-10-21 — Make account deletion and cleanup atomic

- **Problem:** Cancellation or a database failure after deleting a Plex account can leave server/library cleanup unfinished; retrying the missing account returns before cleanup.
- **Proposed fix:** Wrap account, access-link, and orphan database deletion in the existing transaction helper, with notifications and overview rebuild after commit.
- **Affected code:** `src/Application/PlexAccounts/Delete/DeletePlexAccountByIdEndpoint.cs`; account-deletion rollback and cancellation regression tests.
- **Reason:** Not provided.

## I75 — 2026-10-21 — Remove disabled orphan libraries during account deletion

- **Problem:** Deleting the last account with access to a disabled library can leave that library behind when another account keeps its parent server accessible.
- **Proposed fix:** Ignore the enabled-library filter in the existing orphan cleanup, while preserving every library that still has an account reference.
- **Affected code:** `src/Application/PlexAccounts/Delete/DeletePlexAccountByIdEndpoint.cs`; disabled-library cleanup and retained-reference regression tests.
- **Reason:** Not provided.

## I77 — 2026-10-21 — Preserve live notifications during startup history loading

- **Problem:** A delayed startup history response can overwrite notifications already received through the live connection, hiding them until another setup or reload.
- **Proposed fix:** Merge notifications received during the pending snapshot into its result, deduplicating IDs without retaining stale pre-request rows.
- **Affected code:** `src/AppHost/ClientApp/src/store/notificationsStore.ts`; notification startup and live-delivery regression tests.
- **Reason:** Not provided.

## I88 — 2026-10-22 — Forget old Arr resource IDs when switching servers

- **Problem:** Changing an integration's server URL retains external resource IDs from the previous Arr instance, so setup or deletion can send requests for those IDs to the new instance.
- **Proposed fix:** Clear the external download-client and indexer IDs when the normalized server URL changes, preserving API-key-only changes and the current name-based resource adoption.
- **Affected code:** `src/Application/Integrations/Radarr/UpdateRadarrIntegration/UpdateRadarrIntegrationEndpoint.cs`; `src/Application/Integrations/Sonarr/UpdateSonarrIntegration/UpdateSonarrIntegrationEndpoint.cs`; setup/delete consumers and target-change regression tests.
- **Reason:** Not provided.

## I96 — 2026-10-22 — Prevent overlapping library destination saves

- **Problem:** Two destination saves for the same library can finish out of order, restoring an older selection in the UI or database.
- **Proposed fix:** Allow one store-owned destination save per library at a time, disable its picker while pending, retain the previous value on failure, and allow retry without cancelling an accepted save when the dialog closes.
- **Affected code:** `src/AppHost/ClientApp/src/store/libraryStore.ts`; `src/AppHost/ClientApp/src/components/Dialogs/ServerDialog/Tabs/ServerLibrariesTabContent.vue`; destination-save regression tests.
- **Reason:** Not provided.

## I114 — 2026-11-05 — Preserve active settings after a partial write failure

- **Problem:** Writing directly to the active config can truncate it before an I/O failure, leaving malformed settings that reset to defaults on the next load.
- **Proposed fix:** Write a separate adjacent temporary file, replace active config only after a successful write, and clean up this operation's failed temporary file while preserving the existing settings format and reset policy.
- **Affected code:** `src/Settings/ConfigManager.cs`, especially `WriteToConfigFile`, `SaveConfig` and `LoadConfig`; settings save/load regression tests.
- **Reason:** Not provided.

## I115 — 2026-11-05 — Stop logging raw malformed configuration contents

- **Problem:** Malformed legacy configuration containing integration credentials is logged as an entire scalar string, which bypasses normal named-property credential masking.
- **Proposed fix:** Remove the raw configuration-content log while retaining filename/exception diagnostics and existing reset behavior.
- **Affected code:** `src/Settings/ConfigManager.cs`, especially the `LoadConfig` parse-failure handler; settings/logging regression tests.
- **Reason:** Not provided.

## I123 — 2026-11-05 — Exclude draft releases from update checks

- **Problem:** A configured GitHub token with repository push access can return newer unpublished drafts, which Reaparr can advertise as available updates and include in release notes.
- **Proposed fix:** Exclude draft releases at GitHub ingestion while preserving published prereleases, version/channel filtering and existing update behavior.
- **Affected code:** `src/Application/Update/_BackgroundJobs/CheckForUpdateJob/Commands/GetGitHubReleasesCommand.cs`; `CheckForUpdatesCommandHandler` fallback and update-check regression tests.
- **Reason:** Not provided.

## Security proposal 8 — 2026-11-16 — Replace the shared bootstrap administrator password

- **Problem:** Fresh or locally reset installations create an unrestricted administrator using publicly knowable compile-time credentials until the owner changes them.
- **Proposed fix:** Use installation-specific bootstrap credentials delivered through an owner-only provisioning channel, remove password logging, and preserve enrolled credentials across restarts.
- **Affected code:** `src/Application/Authentication/CreateDefaultAppUser/CreateDefaultAppUserCommand.cs`; `src/Application.Contracts/Authentication/DefaultUserAppCredentials.cs`; bootstrap and reset regression tests.
- **Reason:** Not provided.

## Security proposal 9 — 2026-11-16 — Stop credentials leaking through diagnostic logs

- **Problem:** DASH argument logging at Information level can disclose `X-Plex-Token`; raw curl, response-body, and malformed configuration logging can bypass named-property and whole-URL masking for embedded secrets.
- **Proposed fix:** Replace secret-bearing raw diagnostic payloads with safe metadata and redact structured fields before serialization wherever payload diagnostics remain necessary; add logging-pipeline regression coverage.
- **Affected code:** `src/External/DashMpdCliDownloader/DashMpdCliWrapper.cs`; `src/External/_Shared/Extensions/DashMpdCliOptionsExtensions.cs`; `PlexApiClient`; `ConfigManager`; `src/Logging/LogConfig.cs`; diagnostic logging regressions.
- **Reason:** Not provided.

## Security proposal 10 — 2026-11-16 — Constrain credential-bearing HTTP redirects

- **Problem:** Automatically followed redirects can send requests, custom credential headers, and preserved write bodies to an origin other than the configured server; useful downstream exploit impact is not established.
- **Proposed fix:** Disable automatic redirects on affected credential-bearing clients unless required by a supported flow, and approve any required redirect destination before issuing the next request while preserving approved LAN servers.
- **Affected code:** `src/Application/_Shared/Config/Autofac/HttpClientModule.cs`; Radarr and Sonarr HTTP client factories; isolated redirect regression tests.
- **Reason:** Not provided.

## Security proposal 11 — 2026-11-16 — Bind release artifacts to the exact released commit

- **Problem:** Moving-branch and default-ref checkouts combined with version-only downstream inputs do not enforce that tags, frontend, desktop binaries, and Docker images come from the same source commit.
- **Proposed fix:** Resolve the immutable commit behind the release tag, pass that SHA through every contributing checkout, and make initial source selection explicit.
- **Affected code:** `.github/workflows/dev-release.yml`; `.github/workflows/stable-release.yml`; `.github/workflows/desktop-build.yml`; release Docker build callers; `release.config.mjs`; provenance regression checks.
- **Reason:** Not provided.

## Security proposal 14 — 2026-11-17 — Require fresh authentication for credential replacement

- **Problem:** An authenticated session can replace local application credentials without fresh authentication; external-provider step-up would require a provider-specific integration absent from the current trusted-header contract.
- **Proposed fix:** Require current-password verification for local users and verified external-provider reauthentication for proxy users before either username or password replacement.
- **Affected code:** `src/Application/Authentication/UpdateCredentials/UpdateCredentialsEndpoint.cs`; local sign-in and trusted-header authentication; frontend credential form and API callers; authentication regression tests.
- **Reason:** The user asked to skip this fix because its scope had grown beyond their expectations: "skip this fix, i didnt go it would go this far".

## Security proposal 15 — 2026-11-16 — Give native media subprocesses an explicit environment

- **Problem:** The DASH subprocess inherits the application environment because configured temporary-directory values overlay rather than replace parent variables; no code execution or secret theft is established.
- **Proposed fix:** Start native media tools with an empty environment and allowlist only demonstrated operational variables, preserving supported proxy, certificate, locale, helper-path, and temporary-directory behavior.
- **Affected code:** `src/Application/PlexDownloads/_BackgroundJobs/DownloadJob/DashDownloadClient/DashPlexDownloadClient.cs`; `src/External/DashMpdCliDownloader/DashMpdCliWrapper.cs`; subprocess environment regressions.
- **Reason:** Not provided.

## Security proposal 18 — 2026-11-16 — Validate imported Plex destination approval requirements

- **Problem:** Discovery-supplied server URLs are persisted and probed, but whether a remote server owner can supply a recipient-private destination through Plex discovery remains unverified; no exploitable SSRF is established.
- **Proposed fix:** First validate the discovery contract using primary sources and safe local fixtures; only if the boundary is proven, propose approval before first contact and identity consistency checks before credential-bearing use while preserving intended LAN servers.
- **Affected code:** `src/PlexApi/PlexAccount/GetAccessiblePlexServers/GetAccessiblePlexServersCommandHandler.cs`; `src/PlexApi/PlexServer/GetServerStatus/GetServerStatusCommandHandler.cs`; discovery persistence and probe callers.
- **Reason:** Not provided.

## Security proposal 19 — 2026-11-16 — Validate shared-download link substitution risk

- **Problem:** The move copier follows pathname links and validates size after copying; cross-principal disclosure requires unverified shared-directory permissions, a replaceable source, a readable destination, and the copy branch.
- **Proposed fix:** First establish those conditions using source and an adequate separate-identity sandbox with dummy files; only if proven, propose root-bound, link-safe file opening with retained handles, without reopening destination staging or filename collision proposals.
- **Affected code:** `src/Application/PlexDownloads/_BackgroundJobs/MoveDownloadFileJob/Commands/MoveFileWithResumeCommand.cs`; move callers and deployment filesystem permissions.
- **Reason:** Not provided.

## Security proposal 20 — 2026-11-16 — Establish desktop updater publisher authentication

- **Problem:** Velopack package size and checksum verification is established, but independent publisher authentication across native updater and operating-system signing enforcement remains unverified.
- **Proposed fix:** First trace the pinned library, native updater, packaging settings, and supported platform signing rules; validate safe dummy-package rejection where possible, and seek approval before adding any signing or publisher-verification mechanism.
- **Affected code:** `src/Application/_Shared/Config/Autofac/ApplicationModule.cs`; `tools/Build/Workflows/DesktopPackageWorkflow.cs`; pinned Velopack library and native updater; supported-platform signing configuration.
- **Reason:** Not provided.

## I154 — 2026-11-28 — Reject nested Windows export before touching files

- **Problem:** Windows `run --skip-package` can clear files under a nested custom export target before the copy guard rejects it.
- **Proposed fix:** Reject strict nesting before publish or export, preserving default and disjoint targets.
- **Affected code:** `tools/Build/Workflows/DesktopBuildWorkflow.cs`; `FileSystemTasks.CopyDirectory`; desktop run regression tests.
- **Reason:** Not provided.

## I156 — 2026-11-28 — Deduplicate live notification creation against history

- **Problem:** A live notification arriving after history already contains its ID can appear twice and remain visible after dismissal.
- **Proposed fix:** Ignore a live creation for an existing ID and preserve its current hidden state.
- **Affected code:** `src/AppHost/ClientApp/src/store/notificationsStore.ts`, `setNotification`; notification drawer and badge consumers.
- **Reason:** Not provided.

## I157 — 2026-11-28 — Preserve rename error feedback for different folders

- **Problem:** Starting another folder rename can suppress the first row's save-error notification.
- **Proposed fix:** Scope rename response ownership to the folder ID rather than the entire overview.
- **Affected code:** `src/AppHost/ClientApp/src/components/Overviews/FolderPathsOverview.vue`, `saveDisplayName`; folder settings tests.
- **Reason:** Not provided.

## I161 — 2026-12-02 — Honor cancellation during photo totals

- **Problem:** Cancelling a photo browse request does not cancel its unpaged asset count and byte-total query because the shared helper uses `CancellationToken.None`.
- **Proposed fix:** Forward request cancellation to that aggregate for search, unmapped assets, album members, and folder children while preserving totals and paging.
- **Affected code:** `src/Data.Contracts/Extensions/DbContext/DbContextExtensions.PlexPhoto.cs` (`GetPlexPhotoAssetTotalsAsync`) and its callers in `src/Application/PlexLibraries/PhotoBrowse/`.
- **Reason:** Not provided.

## I162 — 2026-12-02 — Stop startup if active downloads cannot be recovered

- **Problem:** A failed startup status write can be counted as a successful recovery, leaving a stale `Downloading` status that blocks the server's download queue.
- **Proposed fix:** Propagate recovery persistence or rollup failures and stop startup before scheduler admission, without retrying or rolling back earlier writes.
- **Affected code:** `RecoverInterruptedDownloadsCommand`, `DownloadTaskUpdateDispatcher`, `Boot.StartAsync`, and their recovery regression tests.
- **Reason:** Not provided.

## I163 — 2026-12-02 — Document routine external notification drops

- **Problem:** The setup guide does not explain that normal delivery can drop notifications when queue or send limits are reached, even if a connection test succeeds.
- **Proposed fix:** Document the existing limits, drop behavior, and lack of retry or replay; distinguish live delivery from synchronous tests without changing behavior.
- **Affected code:** `docs/notifications-setup.md`; delivery behavior in `NotificationDispatcher`.
- **Reason:** Not provided.

## I164 — 2026-12-02 — Don’t save a deleted connection as preferred

- **Problem:** A concurrent deletion can occur between checking a custom connection and saving it as preferred, leaving the server pointing at a deleted connection.
- **Proposed fix:** Make the preferred connection write conditional on the connection still belonging to that server.
- **Affected code:** `SetPreferredPlexServerConnectionEndpoint`; connection ownership regression tests.
- **Reason:** Not provided.

## I165 — 2026-12-02 — Check prebuilt frontend input before publishing

- **Problem:** When frontend generation is skipped, missing default frontend output can be detected only after restore and publish.
- **Proposed fix:** Validate the effective prebuilt input before launching commands, preserving dry-run and frontend generation behavior.
- **Affected code:** `tools/Build/Workflows/DesktopPublishWorkflow.cs`; desktop publish regression tests.
- **Reason:** Not provided.

## I168 — 2026-12-06 — Reject desktop frontend input without a root entry page

- **Problem:** An existing prebuilt frontend directory with only a nested `index.html` passes the directory check. Desktop publish clears the previous `wwwroot` and reports success without a usable root page.
- **Proposed fix:** Require `index.html` at the input root before replacing published assets, leaving valid inputs, dry runs, and absent-directory handling unchanged.
- **Affected code:** `tools/Build/Workflows/DesktopPublishWorkflow.cs`; `tests/UnitTests/Build.UnitTests/Workflows/DesktopPublishWorkflow.UnitTests.cs`.
- **Reason:** Not provided.

## I169 — 2026-12-06 — Reconcile installed frontend dependencies before local desktop generation

- **Problem:** After a lockfile update, desktop publish skips installation when `node_modules` already exists, so a regenerated UI can still bundle the previously installed SDK.
- **Proposed fix:** Run the existing frozen Bun install before local frontend generation even for a warm dependency tree. Leave explicit prebuilt inputs and CI packaging unchanged.
- **Affected code:** `tools/Build/Workflows/DesktopPublishWorkflow.cs`, especially `PrepareFrontendAsync` and `ShouldInstallFrontendDependencies`; desktop publish regression tests.
- **Reason:** Not provided.

## I202 — 2026-12-13 — Preserve retained files during restart preparation

- **Problem:** Restarting a completed file row can delete its retained copy before discovering that the original source is unavailable.
- **Proposed fix:** Preserve completed-file protection during restart preparation and check source eligibility before destructive cleanup.
- **Affected code:** `src/Application/PlexDownloads/Restart/RestartDownloadTaskCommand.cs`, `StopDownloadTaskCommandHandler`, and restart regression tests.
- **Reason:** Not provided.

## I218 — 2026-12-14 — Preserve pending settings during a server alias save

- **Problem:** Refreshing all settings after an alias change can overwrite a newer speed limit or stream preference before autosave.
- **Proposed fix:** Reconcile only the accepted alias for the matching machine and ignore stale alias responses.
- **Affected code:** `src/AppHost/ClientApp/src/store/serverStore.ts`, `settingsStore.ts`, and server dialog tests.
- **Reason:** Not provided.

## I219 — 2026-12-14 — Preserve photo root errors when one feed succeeds

- **Problem:** A successful folder or unmapped-photo request can hide the other request’s failure and leave an incomplete or empty listing without Retry.
- **Proposed fix:** Derive one retryable error from both active feeds, preserving successful rows until recovery.
- **Affected code:** `src/AppHost/ClientApp/src/store/photoBrowsingStore.ts`, `PhotoBrowser.vue`, `PhotoOverviewList.vue`, and photo browsing tests.
- **Reason:** Not provided.

## I220 — 2026-12-14 — Mask account identity in the editor and validation result

- **Problem:** Editing an account reveals identifying fields despite the screenshot masking preference.
- **Proposed fix:** Mask existing account names and validation details by default, with temporary reveal for editing and no changes to saved values.
- **Affected code:** `src/AppHost/ClientApp/src/components/Dialogs/AccountDialog/AccountDialog.vue`, `AccountForm.vue`, `AccountTokenValidateDialog.vue`, and account dialog tests.
- **Reason:** Not provided.

## I221 — 2026-12-25 — Prevent late download admission after server pause

- **Problem:** A queue check that started before the server was paused can schedule a download after the pause command has already checked for active jobs.
- **Proposed fix:** Recheck the server pause flag at queue handoff and worker admission, including before client start, while preserving file progress and resume eligibility.
- **Affected code:** `src/Application/PlexDownloads/Queue/DownloadQueue.cs`, `src/Application/PlexDownloads/_BackgroundJobs/DownloadJob/DownloadJob.cs`, and queue and worker regression tests.
- **Reason:** Not provided.

## I227 — 2026-12-25 — Block bulk actions during photo selection

- **Problem:** While Select All reads additional pages, Download can submit the previous selection and completion can overwrite newer row choices.
- **Proposed fix:** Disable bulk Download and row checkboxes during selection and deselection, keeping Clear and individual downloads available.
- **Affected code:** `PhotoBrowser.vue`, `MediaOverviewBar.vue`, `MediaOverviewTable.vue`, and `photoBrowsingStore.ts`.
- **Reason:** Not provided.

## I229 — 2026-12-25 — Reconcile photo Select All after refresh

- **Problem:** The header can still show every photo selected after a refresh adds unselected photos.
- **Proposed fix:** Invalidate full-selection status after successful replacement without selecting arrivals or discarding explicit choices.
- **Affected code:** `photoBrowsingStore.ts` (`flushPendingRefresh`, `mergePage`) and `MediaOverviewTable.vue`.
- **Reason:** Not provided.

## I230 — 2026-12-25 — Restore the visible photo range after retry

- **Problem:** Retrying a failed later page can reload page one but leave the current viewport empty until the user scrolls.
- **Proposed fix:** Request the active range again after invalidation while retaining position, cancellation and deduplication.
- **Affected code:** `PhotoBrowser.vue`, `photoBrowsingStore.ts`, `MediaOverviewTable.vue`, and `PosterTable.vue`.
- **Reason:** Not provided.

## I233 — 2026-12-25 — Correct custom desktop packaging examples

- **Problem:** The documented Releases commands omit preservation and hit the cleanup guard after publishing.
- **Proposed fix:** Match CI's preservation flag in both recipes and explain cleanup limits and stale files.
- **Affected code:** `tools/Build/README.md`, `DesktopCiPackageCommand.CreateCiSettings`, and `DesktopPackageWorkflow` tests.
- **Reason:** Not provided.

## I234 — 2026-12-25 — Preserve successful queue mutations when refresh fails

- **Problem:** A failed queue read after successful deletion or clearing can leave a retryable confirmation open.
- **Proposed fix:** Return the mutation outcome, release the relevant selection on success and warn separately about stale rows.
- **Affected code:** `downloadStore.refreshAfterSuccessfulCommand`, `DownloadsTable.vue`, `src/AppHost/ClientApp/src/pages/downloads/index.vue`.
- **Reason:** Not provided.

## I235 — 2026-12-25 — Explain unconfirmed or empty download creation

- **Problem:** Rejected creation gives no feedback and a successful zero count can show a positive placeholder.
- **Proposed fix:** Warn when creation is unconfirmed and give a neutral message when nothing new was added.
- **Affected code:** `downloadStore.downloadMedia`, `translateDownloadNotification`, download creation tests.
- **Reason:** Not provided.

## I236 — 2026-12-25 — Wait for saved integration details before editing

- **Problem:** Slow or failed Sonarr/Radarr reads expose a blank editor whose inputs can be overwritten by a late response.
- **Proposed fix:** Show loading and retry states, exposing fields and actions only after the selected detail loads.
- **Affected code:** `integrationStore.openEdit`, `IntegrationDialog.vue`, integration request ownership tests.
- **Reason:** Not provided.

## I237 — 2026-12-25 — Finish integration setup after missed progress

- **Problem:** A successful setup response can leave the Sonarr/Radarr stepper running if the final progress event is missed.
- **Proposed fix:** Complete the open attempt from its own configured response and prevent late events undoing completion.
- **Affected code:** `integrationStore.setupIntegration`, `IntegrationSetupDialog.vue`, integration setup browser tests.
- **Reason:** Not provided.

## I251 — 2026-12-26 — Exclude split releases from automated grabs

- **Problem:** Grabbing one advertised part of a movie or episode can queue the whole Plex version while Sonarr or Radarr tracks only the requested file.
- **Proposed fix:** Exclude split versions from automated search and RSS before counting and paging, reject stale grabs at torrent generation and admission, and preserve manual downloads and independent single-file versions.
- **Affected code:** `src/PublicAPI/Indexer/Torznab/`, `TorznabFeedItemQueryExtensions`, `DownloadTorrentEndpoint`, `AddTorrentEndpoint`, and the hosted Torznab and torrent identity tests.
- **Reason:** Not provided.

## I260 — 2026-12-27 — Preserve air dates in transcoded TV filenames

- **Problem:** Transcoding two date-based episodes from the same season can give both the same filename, allowing the second move to replace the first completed episode.
- **Proposed fix:** Preserve the full air date when cleaning transcoded TV filenames, including when a series year precedes the date, without changing movie naming or move behavior.
- **Affected code:** `DashOutputFileNameCleaner`, `DashPlexDownloadClient`, and the DASH naming and hosted download tests.
- **Reason:** Not provided.

## I261 — 2026-12-27 — Protect another owner's completed file during torrent removal

- **Problem:** When two integrations share a download folder, removing a queued grab with file deletion enabled can delete the other integration's completed file before import.
- **Proposed fix:** Preserve files claimed by surviving completed movie or episode tasks during explicit torrent removal while still deleting exclusively owned files and partials.
- **Affected code:** `DeleteTorrentEndpoint`, `StopDownloadTaskCommandHandler`, `DeleteDownloadTaskFilesCommandHandler`, `DownloadOutputPaths`, and the hosted torrent identity and state tests.
- **Reason:** Not provided.

## Record format

For each denial, record:

- **ID and date:** proposal ID and decision date.
- **Problem:** a short, plain-English explanation.
- **Proposed fix:** the change the user rejected.
- **Affected code:** repository-relative paths or symbols.
- **Reason:** the user's reason, or “Not provided”.
