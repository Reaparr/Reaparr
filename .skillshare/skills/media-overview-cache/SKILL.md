---
name: media-overview-cache
description: ALWAYS load when working on the Reaparr media overview snapshot system — includes the persisted MediaOverview*Snapshot tables, MediaOverviewSnapshotJob, RebuildMediaOverviewCommand, QueueMediaOverviewRebuildCommand, MediaOverviewRebuildCoordinator, GetAllMediaByTypeEndpoint, the GetMediaOverview* commands, the library sync/refresh commands that queue rebuilds, the mediaOverviewStore frontend, or the MediaOverview component. Covers precomputed sort-rank columns, atomic snapshot replacement, the 15-minute rebuild cooldown, the sync/rebuild mutual-exclusion lease, canonical-query fallback, and the rank-key structure.
---

# Media Overview Snapshots

## When to load this skill

Load this skill for **any** work touching:

- `src/Domain/Entities/Plex/MediaOverview*Snapshot.cs` — the five persisted snapshot entities
- `src/Domain/Entities/Base/BaseMediaOverviewSnapshot.cs` — shared snapshot base
- `src/Data/Configurations/MediaOverview*SnapshotConfiguration.cs` — EF mappings and indexes
- `src/Application/PlexMedia/MediaOverview/` — read, rebuild, and rank machinery
  - `GetMediaOverview/GetMediaOverviewCommand.cs` — dispatches by media type
  - `GetMediaOverview/GetMediaOverview{Movie,TvShow,Music,Photo,OtherVideo}Command.cs` — snapshot-backed read path
  - `RebuildMediaOverview/RebuildMediaOverviewCommand.cs` — loads, ranks, and replaces snapshots
  - `RebuildMediaOverview/MediaOverviewRebuildCoordinator.cs` — cooldown, pending set, sync/rebuild lease
  - `QueueMediaOverviewRebuildJob/QueueMediaOverviewRebuildCommand.cs` — request + trigger a rebuild
  - `_Shared/Extensions/MediaOverviewRankBuilder*.cs` — rank assignment
  - `_Shared/Extensions/MediaOverviewSnapshotQueryExtensions.cs` — rank ordering and page-offset guard
- `src/Application/PlexMedia/_BackgroundJobs/MediaOverviewSnapshot/MediaOverviewSnapshotJob.cs` — the Quartz rebuild job
- `src/Application/PlexMedia/GetAll/GetAllMediaByTypeEndpoint.cs` — the `/api/PlexMedia` endpoint
- `src/Application/PlexLibraries/RefreshLibraryMedia/ByType/RefreshPlex*LibraryCommand.cs` — sync commands that queue a rebuild
- `src/Data/ReaparrDbContext.Operations.cs` — `ReplaceOverviewSnapshotAsync` (atomic swap)
- `src/Data/Configurations/MediaOverviewSnapshotConfigurationBase.cs` — shared index mapping
- `src/AppHost/ClientApp/src/store/mediaOverviewStore.ts` — frontend overview store
- `src/AppHost/ClientApp/src/components/MediaOverview/MediaOverview.vue` — overview component
- `src/AppHost/ClientApp/src/lang/*.json` — i18n keys for the media-overview component

## Architecture overview

The media overview "cache" is **not an in-memory cache**. It is a set of **persisted snapshot tables** (one per root media type) that precompute sort **ranks**, so the `GET /api/PlexMedia` endpoint can return any sort/page order by reading precomputed rank columns and joining only the page's rows, instead of running a full sort over the canonical media tables.

```
┌──────────────────────────────────────────────┐
│  Browser: MediaOverview.vue                   │
│  → mediaOverviewStore.refreshMediaData()      │
│  → GET /api/PlexMedia?page=1&size=100&...     │
└──────────────────┬───────────────────────────┘
                   │
┌──────────────────▼───────────────────────────┐
│  Backend: GetAllMediaByTypeEndpoint           │
│  → GetMediaOverviewCommand (dispatch by type) │
└──────────────────┬───────────────────────────┘
                   │ GetMediaOverview*Command
         ┌─────────▼──────────────┐
         │  snapshot read path    │──(sort null / comparisonState /
         │  rank-ordered join     │   empty snapshot / search)──► canonical
         │  MediaOverview*Snapshot│                             Get*MediaByTypeCommand
         └─────────┬──────────────┘                             (full DB query)
                   │ (ranks → page IDs → fetch rows)
┌──────────────────▼───────────────────────────┐
│  SQLite persisted snapshot tables             │
│  MediaOverviewMovieSnapshot etc.              │
└──────────────────────────────────────────────┘
                   ▲
                   │ rebuilt by
┌──────────────────┴───────────────────────────┐
│  MediaOverviewSnapshotJob (Quartz, hourly)    │
│  → RebuildMediaOverviewCommand                │
│    → load → AssignRanks → ReplaceOverviewSnapshotAsync
└──────────────────────────────────────────────┘
```

## Snapshot schema

Five persisted tables (migration `20260913153530_AddMediaOverviewSnapshots`), one root row per canonical media entity:

| Snapshot entity | Base class | Unique FK | Extra rank columns |
|---|---|---|---|
| `MediaOverviewMovieSnapshot` | `BaseEntity` | `PlexMovieId` | `YearRank`, `QualityRank` |
| `MediaOverviewTvShowSnapshot` | `BaseEntity` | `PlexTvShowId` | `YearRank`, `QualityRank` |
| `MediaOverviewMusicArtistSnapshot` | `BaseMediaOverviewSnapshot` | `PlexArtistId` | — |
| `MediaOverviewPhotoAlbumSnapshot` | `BaseMediaOverviewSnapshot` | `PlexPhotoAlbumId` | — |
| `MediaOverviewOtherVideoSnapshot` | `BaseMediaOverviewSnapshot` | `PlexOtherVideoId` | `YearRank`, `QualityRank` (plus persisted `Year`, `VideoQuality`) |

`BaseMediaOverviewSnapshot` carries, per row, the persisted fields the read path needs without joining the canonical entity: `PlexLibraryId`, `SearchTitle`, `NavigationTitleLabel`, `Duration`, `AddedAt`, `UpdatedAt`, `MediaSize`, and the rank columns `TitleRank`, `AddedAtRank`, `UpdatedAtRank`, `DurationRank`, `MediaSizeRank`.

**Movie and TvShow snapshots are different:** they derive from `BaseEntity`, not `BaseMediaOverviewSnapshot`. They persist *only* the rank columns and the `PlexMovieId` / `PlexTvShowId` foreign key; their `SearchTitle`, `Year`, `AddedAt`, `UpdatedAt`, `Duration`, `MediaSize`, and `VideoQuality`/`Quality` properties are `[NotMapped]`. The read path for movies/TV joins these values from the canonical entity at query time instead of reading them from the snapshot. Do not assume those fields are stored on the movie/TV snapshot tables.

### Rank columns

Every rank column is a zero-based integer ordering over the full (all-library) root set, computed at rebuild time:

- `TitleRank` — natural-sort title order (`StringComparison.OrdinalIgnoreCase.WithNaturalSort()`), ID tie-break
- `YearRank` — year order (movie, TV, other-video only)
- `AddedAtRank`, `UpdatedAtRank`, `DurationRank`, `MediaSizeRank` — corresponding order
- `QualityRank` — video-quality order (movie, TV, other-video only)

`MediaOverviewSnapshotQueryExtensions.ResolveRankProperty` maps a `SortType` to the rank column name used in the EF `OrderBy`/`OrderByDescending`.

## Read path

`GetAllMediaByTypeEndpoint` builds a `MediaQueryFilter` from the query string and sends `GetMediaOverviewCommand`, which dispatches to the per-type `GetMediaOverview*Command`. Each per-type handler:

1. Resolves the sort (via `QueryOptions.ResolveSort()`).
2. **Falls back to the canonical query** (`GetMovieMediaByTypeCommand`, etc.) when:
   - `filter.ComparisonState` is set, **or**
   - the resolved sort is `null` (unsupported/absent sort).
3. Resolves the allowed library IDs. If none, returns an empty result.
4. If **any allowed library has canonical roots but no snapshot rows** for the requested family, use the canonical query for the entire scope (`SnapshotMissing`). Empty libraries do not require snapshots.
5. Otherwise builds a rank-ordered snapshot query, joins it against the filtered canonical candidates, builds the page of IDs via `MediaNavigationIndexBuilder`, fetches the page rows, restores page order, applies comparison state, and assembles the `PagedMediaQueryResult` (statistics + navigation indexes + metadata).

The endpoint validator and the command validators both enforce `MediaOverviewSnapshotQueryExtensions.IsPageOffsetRepresentable` — a requested `(page - 1) * pageSize` that overflows `int` is rejected up front.

## Rebuild path

`MediaOverviewSnapshotJob` is a Quartz job (`DisallowConcurrentExecution`, `StoreDurably`, `RequestRecovery`):

- Scheduled with cron `0 5 * * * ?` (5 minutes past every hour, UTC, misfire `DoNothing`) — deliberately placed away from the hourly refreshes and ten-minute connection checks.
- Also triggered at startup (`BackgroundJobsSetup.TriggerRecurringJobs`) and on demand via `QueueMediaOverviewRebuildCommand`.

Its `Execute`:
1. Calls `_coordinator.BeginRebuild(now)` to claim a rebuild scope; skips (completes) if no pending media types and within cooldown.
2. Sends `RebuildMediaOverviewCommand` (all types, or the scope's subset).
3. On failure, logs, captures telemetry, and sets the job result.
4. In `finally`, `CompleteRebuild(...)` may return a follow-up scope; if so, re-triggers the job (`TriggerFollowUpRebuildAsync`), and on trigger failure calls `CancelPendingRebuild`.

`RebuildMediaOverviewCommandHandler`:
1. Acquires the rebuild lease (`AcquireRebuildLeaseAsync`).
2. For each requested media type, `RebuildRootAsync` loads the source rows, calls the type-specific `AssignRanks`, and calls `ReplaceOverviewSnapshotAsync` to swap the table.

## Atomic replacement

`ReaparrDbContext.ReplaceOverviewSnapshotAsync<T>` replaces a snapshot table without a read-uncommitted gap:

1. If `rows` is empty and the table has rows, `ExecuteDeleteAsync` clears it.
2. Otherwise it creates `CREATE TEMP TABLE OverviewStage AS SELECT * FROM <table> WHERE 0`, bulk-inserts the new rows into the stage table (outside the main DB's immediate transaction), then probes whether the stage differs from the current table by comparing the unique FK key and every non-key column with `COLLATE BINARY`.
3. If unchanged, it is a no-op (returns `Result.Ok`).
4. If changed, it deletes the current rows and `INSERT INTO <table> SELECT s.* FROM OverviewStage s INNER JOIN <source> m ON m.<id> = s.<key>` inside a single transaction — so rows whose parent entity disappeared during the rebuild are dropped rather than resurrected.

The unique FK (`PlexMovieId`, etc.) is the row identity; each snapshot table holds exactly one row per canonical media ID.

## Invalidation (rebuild request)

There is no dirty-mark or invalidation of in-memory state. A change that affects overview data queues a rebuild:

```
RefreshPlex{Movie,TvShow,Music,Photo,OtherVideo}LibraryCommand
  → QueueMediaOverviewRebuildCommand(<mediaType>)
```

Other callers that send `QueueMediaOverviewRebuildCommand` (with a specific type or `null` for all): account delete, server delete, account/server access refresh, server online-status change, and set-server/set-library-enabled endpoints.

`QueueMediaOverviewRebuildCommandHandler`:
1. `_coordinator.RequestRebuild(mediaType, now)` — returns `false` (already pending, or within the 15-minute cooldown) meaning no trigger is needed, and the command succeeds without firing the job.
2. Otherwise it triggers `MediaOverviewSnapshotJob` via the scheduler; on trigger failure it calls `CancelPendingRebuild`.

## Rebuild coordinator

`MediaOverviewRebuildCoordinator` (single instance, registered in `QuartzModule`) owns all rebuild state:

- **Cooldown** — `_rebuildCooldown = 15 minutes`; a media type that rebuilt successfully within the cooldown window is not rebuilt again.
- **Pending set** — `RequestRebuild` records pending media types (or `pendingAll` for a null type); requests made while the job is already active accumulate and produce a follow-up rebuild instead of a second job.
- **Mutual-exclusion leases** — `AcquireLibrarySyncLeaseAsync` and `AcquireRebuildLeaseAsync`:
  - Library sync (`LibrarySyncJob`) takes a sync lease; a rebuild takes the rebuild lease.
  - Only an **active** rebuild excludes library sync. A rebuild *waiting* to start does not stall unrelated server syncs.
  - A rebuild waits until no sync is active (`_activeSyncCount == 0`).
- **Follow-up / failed scope** — `CompleteRebuild` records last-success timestamps, retains a failed rebuild's scope as pending when a new request arrived mid-flight, and returns a follow-up scope to re-trigger the job.

## Rank assignment

`MediaOverviewRankBuilder` (a `partial static` class split across per-type files) computes ranks:

- The generic `AssignRanks` sorts a permutation of indices with a comparer per column (`Compare` with ID tie-break) and writes each row's zero-based rank.
- Title uses the natural-sort comparer; the other columns use `Comparer<T>.Default`.
- Movie/TV call the parameterless `snapshots.AssignRanks()` overload; music/photo/other-video pass an explicit `MediaOverviewRankValue` dictionary built from the source projection (used because some values — e.g. photo duration/size — are computed from memberships rather than stored directly on the row).

## Frontend error handling

`mediaOverviewStore.ts`:

- `state.mediaLoadError` — set `true` when `refreshMediaDataForGeneration` receives null data or an error; set `false` at the start of each request.
- `retryMediaLoad()` — re-runs `refreshMediaData()`; wired to a manual "Retry" button (there is **no** automatic countdown retry).

`MediaOverview.vue`:

- Renders the error `QAlert` when `mediaOverviewStore.mediaLoadError` is set, showing `media-load-failed` and a `retry-media-load` button.
- The zero-items warning branch uses `no-media-items-available` (all-media mode), plus `no-search-results`, `no-filter-results`, `library-not-yet-synced`, `no-data`, and `could-not-display`.

## i18n keys

| Key | Purpose |
|-----|---------|
| `components.media-overview.media-load-failed` | Shown when the media request fails/returns null |
| `components.media-overview.retry-media-load` | Label for the manual retry button |
| `components.media-overview.no-media-items-available` | Shown in all-media mode when a request succeeded but there are 0 items |
| `components.media-overview.no-search-results` / `no-filter-results` | Empty states for search/filter |
| `components.media-overview.library-not-yet-synced` / `no-data` / `could-not-display` | Other empty/error states |

## Service registration

- `MediaOverviewRebuildCoordinator` → `IMediaOverviewRebuildCoordinator`, `SingleInstance`, in `QuartzModule`.
- `MediaOverviewSnapshotJob` is scheduled in `BackgroundJobsSetup` (not warmup-driven; `Boot.cs` triggers the recurring jobs, which includes this job).

## Canonical-query fallback conditions

The snapshot read path is **bypassed** (full DB query runs) when any of:

- `filter.ComparisonState` is set,
- the resolved sort is `null`,
- an allowed, nonempty library lacks snapshot coverage (`SnapshotMissing`), even when other libraries are warm.

The snapshot tables store *unfiltered* root rows; filters (search text, country/genre/role/quality/language) are applied by joining the rank-ordered snapshots against the filtered canonical query, so filtered results still benefit from the precomputed ordering.

## Common pitfalls

### 1. Movie/TV snapshots store only ranks
`MediaOverviewMovieSnapshot` and `MediaOverviewTvShowSnapshot` derive from `BaseEntity`; their sortable value fields are `[NotMapped]`. Any code that reads `SearchTitle`/`Year`/`Duration`/etc. off those rows will get defaults — join the canonical entity for values. The other three snapshots persist those values via `BaseMediaOverviewSnapshot`.

### 2. A new sort field needs a new rank column
`ResolveRankProperty` maps each `SortType` to one rank column name. Adding a supported sort field requires a new `*Rank` column on the relevant snapshot entity, a rebuild that assigns it in `MediaOverviewRankBuilder`, and (if the column must be queryable) an index in the snapshot configuration.

### 3. Stale ranks until the rebuild runs
Ranks are precomputed and only refreshed by `MediaOverviewSnapshotJob`, which is subject to the 15-minute cooldown and the sync/rebuild lease. Immediately after a library sync, an overview request may still read the previous ranks until the queued rebuild completes. The read path never returns stale data as an error; it serves whatever the current snapshot table holds.

### 4. Rebuild and sync are mutually exclusive
`LibrarySyncJob` holds a sync lease and `RebuildMediaOverviewCommand` holds the rebuild lease. A rebuild blocks a sync and vice versa; a *waiting* rebuild does not block sync. Do not remove the lease acquisition — doing so lets a rebuild rank rows while a sync deletes/reinserts them, producing orphaned or half-ranked snapshots.

### 5. The atomic swap drops vanished parents
`ReplaceOverviewSnapshotAsync` publishes via `INNER JOIN` against the source table inside the publication transaction, so rows whose parent entity was deleted mid-rebuild are not written back. Do not "simplify" this to a delete-then-insert that skips the join, or deleted media will reappear in overviews.

### 6. Snapshot state persists across tests
The snapshot tables live in the database. Integration tests that touch overviews must account for pre-existing snapshot rows (or rebuild them), not an in-memory singleton that resets between runs.

## Related ADRs / issues

- The earlier in-memory `MediaQueryCache` (dirty-mark invalidation, 503-on-miss, `SuppressInvalidation`, `SyncQuietPeriod`, `BuildCache` warmup, `MediaSortNormalizer`) has been **removed**. Do not reference those symbols; the persisted-snapshot system above replaced it.
