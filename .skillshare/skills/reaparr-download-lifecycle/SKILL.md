---
name: reaparr-download-lifecycle
description: Use when creating, changing, or reviewing Reaparr Plex download lifecycle code — admission, task hierarchy, download/move state authority, queue scheduling, Quartz jobs, progress persistence and patches, pause/stop/delete/restart/recovery, competing operations, or download telemetry/notification.
---

# Reaparr Download Lifecycle

Load `reaparr-backend` first for backend work, `reaparr-frontend` and `reaparr-pinia-store` for ClientApp. Follow `reaparr-command-handler-patterns` for command dispatch, `reaparr-database-performance` for persistence and `reaparr-backend-telemetry` for capture. Paths below are relative to `src/Application/PlexDownloads/` unless qualified.

## Follow one file through the queue

Start with the selected root and its actual downloadable leaves. `DownloadTaskKey` identifies type, ID, server and library. A movie, episode or track can have multiple parts; a selection is not necessarily one file. Check photo and other-video paths too. `DownloadStatus` is persisted; `DownloadTaskPhase` is derived. Inspect `src/Domain/_Shared/Enums/` and the phase and action mappings rather than copying enum values. Keep persisted identities and generated client actions compatible.

| Stage | Owner and decision |
| --- | --- |
| Admission | `Create/CreateDownloadTasksCommandHandler.cs` validates selections and dispatches generation by media family. Generation persists tasks. A positive creation report triggers a queue check for distinct servers and a refresh, not a completion event. Integration requests allow movies and TV including seasons and episodes. Photos cannot carry quality or part selectors. |
| Selection | `Queue/DownloadQueue.cs` serializes checks. Check pause, enabled and online state, scheduled/executing keys and persisted phases. Missing or mismatched active files block selection; a file already handed to transfer need not block the next download. Follow candidate priority and retry deadlines, including progress and manual restart, before changing backoff. |
| Execution | `_BackgroundJobs/DownloadJob/DownloadJob.cs` resolves storage and selects Direct or DASH. It checks `CanStartDownload` again after client selection because pause or stop may win. Preserve specific authentication, Plex Pass, source, connection and storage outcomes. Cancelled client start calls `StopAsync` and requests `Paused` (`AutoPaused` during host shutdown), not destructive stop. |
| Handoff | `DownloadJobListener.JobWasExecuted` checks **both** a completed job outcome and persisted `DownloadFinished` before checking the move queue. It also requests a server download queue check on the normal path. Quartz completion is not file delivery. Don't put queue advancement in each client. |
| Transfer | `_BackgroundJobs/MoveDownloadFileJob/MoveDownloadFileJob.cs` checks eligibility and `MoveDownloadFileFromFileTaskCommand` rechecks under the path reservation. Only an explicit Start with the current `MovePaused` revision (including zero) may resume it on the first firing. A second pause supersedes that intent. An existing automatic job needs a separate resume trigger; automatic selection, older payloads and delayed retries must respect a manual pause. Trace `.reaptemp`, keep-in-downloads, resume offset versus actual file length and final byte validation before changing cleanup. Preserve the only good file. Failed moves with retries left schedule a separate one-shot trigger keyed by firing, not another concurrent move. |
| Completion | After `MoveFinished`, `OnFileMovedAsync` receives the actual final path and byte count. Only a committed transition to `Completed` permits folder cleanup. Check queue continuation separately for success, cancellation, missing work, retry and terminal failure. Cancelling one job must not cancel unrelated waiting moves; host shutdown is different. |

## State authority and competing operations

`_BackgroundJobs/DownloadJob/Notifications/DownloadTaskUpdateDispatcher.cs` coordinates status changes, parent rollups, lifecycle effects and patches. Preserve explicit persistence operations such as stop's progress reset and deletion's removal of rows. Don't create a parallel lifecycle in a client, listener or UI.

- `ApplyStatusAsync` takes a progress gate and reads current persisted status. `expectedStatus` is conditional: moved output requires `MoveFinished`, a paused-part handoff requires `Paused` and the captured revision, and pause protects the observed status. Other calls need not supply a precondition. A stale revision can return **before** any write. A guarded update affecting no rows refreshes or retires local state. An OK result need not mean a transition committed.
- A late download pause cannot undo file transfer; a late pause cannot overwrite `MoveFinished` or `Completed`. A second manual pause can supersede a pending part resume even without a status change. For start handoff, `QueuePausedPartAsync` reports `Committed` separately from `Outcome`: a failed follow-up can still leave a queued sibling. `UndoFailedHandoff` must not stop an already-running job or restore parts this request did not queue. Test both competing operations and the loser, not just the last status.
- Status patches have an immediate path. Progress ticks are coalesced; preserve buffered bytes at pause/handoff and prevent stale writes after finalization or deletion. Follow backend **Cancellation-token use with Results** for terminal writes. Never reuse an already cancelled job token for mandatory cleanup.

## Snapshot and incremental updates

- `GetSnapshotAsync` captures per-server sequence watermarks **before** reading the database. `src/Data.Contracts/Extensions/DbContext/DbContextExtensions.DownloadSnapshot.cs` builds an ordered tree and counts leaves. Stable source links belong here, not in ticks. For supported catalog roots match media family, server, library and rating key. Missing or ambiguous matches leave a visible row without a link. Only descendants in the same scope inherit it.
- In `BuildServerSnapshot` visit each child once. Sum byte totals, retain the maximum raw download and transfer speeds separately, and use `DownloadTaskActions.Aggregate` for parent status. Choose speed, percentage and ETA from the **displayed node's** phase, not a child's displayed speed. File transfer uses transferred bytes; completed nodes show 100%, zero speed and zero time remaining. Don't recompute the tree on every client tick.
- The dispatcher publishes changed nodes and ancestors, and orders deletion and upsert patches with per-server sequences. Keep `DownloadPatchMessagePackDTO` aligned with `src/AppHost/ClientApp/src/store/downloadStore.ts`. Replay patches newer than the snapshot watermark; follow `reaparr-pinia-store` for overlapping reads, deletion and reconnect. A new snapshot must rebuild stable data without waiting for another tick.

## Pause / stop / delete

- **Pause** (`PauseDownloadTaskCommand`, `AutoPause` flag): pause waiting siblings before interrupting an active download or move so its queue continuation cannot start a selected sibling. Recheck the phase after interruption: a restarted transfer may need `StopDownloadTaskJob` rather than a move pause. Never reset a `MoveFinished`/`Completed` task.
- **Stop** (`StopDownloadTaskCommand`): stops the download job and the move job, optionally deletes partial files (`DeleteDownloadTaskFilesCommand`, skipped in `Completed` phase where the file is already at destination), then `ResetDownloadTaskProgress(key, DownloadStatus.Stopped)` and notifies `Stopped`. Multi-child parents skip inactive children; `Command.DeleteFiles` deletes only non-completed files.
- **Delete** (`DeleteDownloadTasksByKeyCommand` + `DeleteDownloadTaskFilesCommand`): deletes selected leaves, prunes only orphaned parents, then `OnTasksDeletedAsync` publishes one batched deletion patch. Normal Stop and queue removal use `PartialsOnly`: preserve plain files even after Clear Completed and requeue; require transfer evidence and exclude other owners before unlinking a partial. Explicit integration deletion and restart retain their separate source-cleanup semantics. Never prune past the category root.

## Restart / recovery

- **Restart** (`RestartDownloadTaskCommand`): marks the group `Restarting`, stops each child, marks it `Restarting` and refreshes its source before requeueing. Trace each media family's failure and cancellation paths separately. A replaced music source needs a snapshot refresh even if a later child fails: patches omit filenames. Do not confuse an individual refresh failure with startup recovery of an interrupted restart.
- **Recovery** (`RecoverInterruptedDownloadsCommand`, run before the scheduler starts): finds file tasks stuck in `Downloading`, `Moving`, `MoveFinished`, `Restarting` and maps `Moving`→`AutoMovePaused`, `MoveFinished`→`Completed`, `Restarting`→`Stopped`, else→`AutoPaused`. Shutdown interrupts running moves before `AutoPauseActiveDownloadsCommand` snapshots the remaining jobs. Interrupted transfers record `AutoMovePaused` during host shutdown; automatic pause must never override a manual pause. After recovery the move queue selects `DownloadFinished` and `AutoMovePaused`, not `MovePaused` or `MoveError`.

## Notifications and telemetry

- For file lifecycle notifications inspect `NotifyFileStatusAsync` at the committed transition. Check the exact previous/current pair and payload. `MoveFinished` to `Completed` requires moved output to notify; recovery can mark completion without it. Never infer completion from bytes received, a successful job, a UI click or status alone. Keep external delivery failure isolated from state logs, rollups and UI updates.
- Root status changes with lifecycle metadata feed `DownloadLifecycleChanged`. A file notification, root lifecycle event, attempt span and `SendNotificationResult` error are different facts. Don't emit another outcome per client, child or tick.

## Verification cases

Use these cases to design coverage. For requested execution follow the layer test skills within root **Verification scope**. Use controlled ordering rather than delays:

- Mixed selections and zero new tasks; two checks for one server versus independent servers; a paused or disabled server and an active key already in transfer.
- Pause during client selection, a stale sibling resume after a second pause, and completion racing cancellation. Check persisted bytes, surviving files, losing updates and absence of duplicate notifications.
- Retry versus exhausted retries, recovery of interrupted states, and deletion while progress is buffered. Assert the next eligible work and no resurrection of removed nodes.
- Mixed download and transfer children, duplicate rating keys and missing catalog rows. Race a patch against an in-flight snapshot, reconnect with a new sequence and verify stable links, progress, deletion and selection in the actual consumer.
