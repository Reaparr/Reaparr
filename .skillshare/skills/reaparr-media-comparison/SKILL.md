---
name: reaparr-media-comparison
description: Use for all Reaparr cross-library media comparison work — writing/running comparisons, projecting comparison state into browse DTOs, persisting scopes and hit rows, scheduling comparison jobs, showing the comparison details dialog, or modifying the comparison pipeline in any backend or frontend layer. Covers Movie, TvShow (with seasons/episodes), and Music (artists/albums/tracks).
---

# Reaparr Media Comparison

## Purpose

This skill must be loaded before any work on the Reaparr cross-library media comparison feature. It covers the full backend pipeline (scheduling, execution, persistence, projection, details) and the frontend display (badge rendering and the details dialog). Load `reaparr-backend` first for backend changes; load `reaparr-frontend` and `reaparr-frontend-components` first for frontend changes.

The comparison feature answers: for each item in a remote Plex library, does **any current owned library** have the same title, and is the remote copy a higher-quality upgrade candidate? A remote item is not considered missing just because some owned libraries lack it; one current owned-library hit is enough to make it owned.

## Supported Media Families

Comparison is implemented for three library families, gated by `PlexMediaType.SupportsComparison()` (`Movie`, `TvShow`, `MusicArtist`):

- **Movie** — one hit table (`PlexMovieComparison`), one scope row per library pair.
- **TvShow** — three hit tables (`PlexTvShowComparison`, `PlexSeasonComparison`, `PlexEpisodeComparison`). Seasons and episodes are matched only within an already-matched show/season context.
- **Music** — three hit tables (`PlexMusicArtistComparison`, `PlexMusicAlbumComparison`, `PlexMusicTrackComparison`). Album/track completeness feeds the `Partial` / `PartialAndHigherQuality` states on artists.

All other media types (`PhotoAlbum`, `OtherVideos`, etc.) are out of scope and `SupportsComparison()` returns `false`.

## Architecture Overview

```
┌─────────────────────────────────────────────────────────────────┐
│                         WRITE PATH                              │
│                                                                 │
│  LibrarySyncJobListener (after a sync completes)                │
│  AddOrUpdatePlexLibrariesCommandHandler (ownership/access)     │
│  SetServerOwnedEndpoint (OwnedOverride change)                  │
│  SetLibraryEnabledEndpoint (library enable/disable)            │
│  RefreshPlexMusicLibraryCommand (music library refresh)        │
│        │                                                        │
│        ▼                                                        │
│  ScheduleAffectedLibraryComparisonJobsCommand                   │
│    - Given ONE library ID, finds same-type remote↔owned pairs  │
│    - Uses WhereIsOwned()/WhereIsNotOwned() for ownership       │
│    - Schedules a one-shot Quartz job per pair (with a delay)   │
│        │                                                        │
│  InvalidateLibraryComparisonJobsCommand (ownership/delete/     │
│    disable changes) — deletes queued jobs + persisted hit      │
│    rows + scope rows for the affected libraries                │
│        │                                                        │
│        ▼                                                        │
│  PlexLibraryComparisonJob (one-shot Quartz job)                 │
│    - Payload = (OwnedPlexLibraryId, RemotePlexLibraryId)       │
│    - Validates ownership/type, dispatches the compare command  │
│    - On completion writes LibraryComparisonCompletedDTO        │
│      into MergedJobDataMap → published via SignalR             │
│        │                                                        │
│        ▼                                                        │
│  CompareMoviePlexLibraryCommandHandler                          │
│  CompareTvShowPlexLibraryCommandHandler                         │
│  CompareMusicPlexLibraryCommandHandler                          │
│    - Load remote + owned media from DB                          │
│    - Match by GUID waterfall, then title+year                   │
│    - Compare quality (VideoQuality.ToId(); music audio)        │
│    - Write hit rows + scope row via ExecuteTransactionAsync    │
└─────────────────────────────────────────────────────────────────┘

┌─────────────────────────────────────────────────────────────────┐
│                         READ PATH                               │
│                                                                 │
│  GetMovieMediaByTypeCommand (overview browse)                   │
│  GetTvShowMediaByTypeCommand                                    │
│  GetMusicArtistMediaByTypeCommand                               │
│  GetMediaOverviewMovie/Music/TvShowCommand (overview cards)     │
│  GetMediaDetailByIdEndpoint (detail view)                       │
│        │                                                        │
│        ▼                                                        │
│  ApplyComparisonStateCommandHandler                             │
│    - Checks library ownership via WhereIsOwned()                │
│    - Routes to one of 6 sub-handlers by media type + direction  │
│        │                                                        │
│        ├── ApplyRemoteMovieComparisonStateCommand               │
│        ├── ApplyRemoteTvShowComparisonStateCommand              │
│        ├── ApplyRemoteMusicComparisonStateCommand               │
│        ├── ApplyOwnedMovieComparisonStateCommand                │
│        ├── ApplyOwnedTvShowComparisonStateCommand               │
│        └── ApplyOwnedMusicComparisonStateCommand                │
│                                                                 │
│    Each sub-handler sets PlexMediaSlimDTO.ComparisonId (int    │
│    state) per item. Pending is set when no current scope       │
│    exists but an active comparison job is queued/processing.   │
│        │                                                        │
│        ▼                                                        │
│  GetMediaComparisonDetailsEndpoint (user clicks a badge)        │
│    → GetMovie/TvShow/Music MediaComparisonDetailsCommand        │
│    → PlexMediaComparisonDetailsDTO (per-row upgrade/missing)    │
└─────────────────────────────────────────────────────────────────┘
```

## Key Entities

### PlexComparisonState (scopes table)

One row per `(RemotePlexLibraryId, OwnedPlexLibraryId, MediaType)`. The triple is enforced as a unique index in `PlexComparisonStateConfiguration.cs`.

| Field | Purpose |
|-------|---------|
| `RemotePlexLibraryId` | Remote library being compared from |
| `OwnedPlexLibraryId` | Owned library being compared to |
| `MediaType` | `Movie`, `TvShow`, or `MusicArtist` |
| `CompletedAt` | When comparison finished |

**There are no per-scope `UpdatedAt` snapshots.** A scope row simply marks that a library pair has been compared. Freshness is tracked on `PlexLibrary` itself (`ContentChangedAt`, `SyncedContentChangedAt`, `SyncedAt`, `Outdated`). When a library's ownership, enabled state, or content changes, `InvalidateLibraryComparisonJobsCommand` deletes the affected scope and hit rows, forcing a re-comparison. During comparison, `LibraryComparisonSnapshot` captures those `PlexLibrary` fields and aborts if a library changes (or is mid-sync) while the comparison runs.

### Hit Tables (one per media granularity)

- `PlexMovieComparison` — `(RemotePlexLibraryId, OwnedPlexLibraryId, RemotePlexMediaId, OwnedPlexMediaId)`
- `PlexTvShowComparison`, `PlexSeasonComparison`, `PlexEpisodeComparison` — same key pattern
- `PlexMusicArtistComparison`, `PlexMusicAlbumComparison` — key pattern plus `MatchType` / `ComparedAt` (no quality fields)
- `PlexMusicTrackComparison` — key pattern plus `HitState`, `RemoteAudioQuality`/`OwnedAudioQuality`, `RemotePlexMediaDataId`/`OwnedPlexMediaDataId`, `MatchType`, `ComparedAt`

Video-family hit rows (`Movie`/`TvShow`/`Season`/`Episode`) have:
- `HitState`: `Matched` (0) or `HigherQuality` (1)
- `RemoteQuality` / `OwnedQuality`: snapshot `VideoQuality` values
- `MatchType`: which waterfall layer produced the match
- `ComparedAt`: timestamp

Music artist/album rows store only a match (`MatchType`, `ComparedAt`). Music track rows store `HitState` plus representative audio classifications and the file IDs behind them.

**CRITICAL**: A `Matched` row is stored when quality is equal or owned is better. **Missing** is derived via anti-join, not stored: when browsing a remote library, a remote media item is `Missing` only if it has NO hit row in ANY current owned-library scope. If at least one current owned library has a hit, the item is `Owned` unless any hit is `HigherQuality`.

### Enums

**`PlexMediaComparisonState`** (the projected browse state, carried as `PlexMediaSlimDTO.ComparisonId`):
| Value | Meaning |
|-------|---------|
| `Unknown` (-1) | Invalid/unmapped persisted value fallback |
| `NotCompared` (0) | No current scope for this library pair / direction |
| `Owned` (1) | Current scope exists; item matched at least one current owned target at equal-or-better quality |
| `Pending` (2) | Comparison queued/processing, no current scope yet — show spinner |
| `Missing` (3) | Current scope exists; remote item has zero hits across all current owned libraries |
| `HigherQuality` (4) | Current scope exists; at least one hit is an upgrade candidate where remote quality exceeds owned quality |
| `Partial` (5) | Top-level item owned, but child media (seasons/episodes, albums/tracks) are missing |
| `PartialAndHigherQuality` (6) | Top-level item owned, but child media are both missing and available at higher quality |

**`PlexMediaComparisonHitState`** (stored in hit rows): `Matched` (0) / `HigherQuality` (1).

**`PlexMediaComparisonMatchType`**:
`None` (0), `TmdbGuid` (1), `ImdbGuid` (2), `TvdbGuid` (3), `NormalizedTitleAndYear` (4), `NormalizedTitleYearAndDuration` (5), `ParentAndChildNumbers` (6), `MusicBrainzArtistId` (7), `MusicBrainzReleaseId` (8), `MusicBrainzReleaseTrackId` (9), `PlexArtistGuid` (11), `PlexAlbumGuid` (12), `PlexTrackGuid` (13). (Value 10 is unused.)

## Matching Waterfall

### Movie / TvShow (top-level items)

Each level returns ALL matching candidates (not just the first):

1. **TMDB GUID** — `Guid_TMDB` match
2. **IMDB GUID** — `Guid_IMDB` match
3. **TVDB GUID** — `Guid_TVDB` match
4. **SearchTitle + Year + Duration** — case-insensitive `SearchTitle` + exact `Year` + exact `Duration` (only when `Duration > 0` on both sides)
5. **SearchTitle + Year** — case-insensitive `SearchTitle` + exact `Year` (fallback when duration mismatch or zero)

Quality comparison: `remoteQuality.ToId() > ownedQuality.ToId()` — uses the project's quality ID mapping (not raw enum ordering).

**TV-specific**: Shows match by the waterfall above. Seasons and episodes are matched only within an already-matched show/season context, by `SeasonNumber` / `EpisodeNumber`, producing `ParentAndChildNumbers` match rows. A season/episode mismatch does not invalidate the show match; it contributes to `Partial` state.

### Music (artists, albums, tracks)

- **Artist**: `PlexArtistGuid` → `MusicBrainzArtistId` → `NormalizedTitleAndYear` (fallback, with MusicBrainz conflict guard).
- **Album**: `PlexAlbumGuid` → `MusicBrainzReleaseId` → `NormalizedTitleAndYear`.
- **Track**: `PlexTrackGuid` → `MusicBrainzReleaseTrackId` → `ParentAndChildNumbers` (disc/track position within a matched album).

Track quality is audio-based: a representative file per side is chosen, classified via `ClassifyAudioQuality()`, and compared with `IsHigherAudioQualityThan()`. Unknown or incomparable encodings stay `Matched` rather than becoming upgrades.

## Scheduling

Comparison is driven by **one-shot Quartz jobs**, not a persistent queue table. There is no `LibraryComparisonJobQueue` entity and no `Queued/Processing/Completed` status column.

### `PlexLibraryComparisonJob` (one-shot `IJob`)

- Payload: `PlexLibraryComparisonJobPayload(int OwnedPlexLibraryId, int RemotePlexLibraryId)`.
- Job key: `PlexLibraryComparisonJob.GetJobKey(ownedId, remoteId)` → `LibraryComparisonJob_{ownedId}_{remoteId}`.
- Validates that the remote library is not owned, the owned library is owned, the two libraries differ, and both are the same comparable type, then dispatches `CompareMoviePlexLibraryCommand`, `CompareTvShowPlexLibraryCommand`, or `CompareMusicPlexLibraryCommand`.
- On success, writes `LibraryComparisonCompletedDTO` into `MergedJobDataMap`, which the Quartz job-status serialization surface turns into a SignalR status update.

### `ScheduleAffectedLibraryComparisonJobsCommand`

Given ONE library ID: resolves the source library, skips non-comparable types, finds same-type candidates, forms remote↔owned pairs (comparison always flows remote→owned regardless of which side changed), and schedules a one-shot job per pair after `_comparisonJobDelay`. Reuses/re-schedules existing job keys when a trigger is already present or spent.

### `InvalidateLibraryComparisonJobsCommand`

Given a set of library IDs: cancels and deletes any queued comparison jobs involving them, then deletes every hit row and scope row touching those libraries (movie, tv show, season, episode, music artist/album/track comparisons, and scopes).

### Enqueue hooks

- `LibrarySyncJobListener.JobWasExecuted` — after a sync completes, sends `ScheduleAffectedLibraryComparisonJobsCommand`.
- `AddOrUpdatePlexLibrariesCommandHandler` — after access/ownership changes, sends `InvalidateLibraryComparisonJobsCommand` then `ScheduleAffectedLibraryComparisonJobsCommand`.
- `SetServerOwnedEndpoint` — after `OwnedOverride` change, sends both commands.
- `SetLibraryEnabledEndpoint` — on disable, sends `InvalidateLibraryComparisonJobsCommand`.
- `RefreshPlexMusicLibraryCommand` — after a music refresh, sends `InvalidateLibraryComparisonJobsCommand`.

## Concurrency and SQLite

### BusyTimeout

Set to **120 seconds** in `DbContextConnections.cs` (`BUSY_TIMEOUT_SECONDS`), supplied via `SqliteConnectionStringBuilder.DefaultTimeout`. WAL mode is enabled, with additional PRAGMAs applied at startup and connection open. The DbContext defaults to `QueryTrackingBehavior.NoTracking`.

### ExecuteTransactionAsync

`IReaparrDbContext.ExecuteTransactionAsync<T>(Func<IReaparrDbContext, CancellationToken, Task<T>>, ...)` runs the operation in an immediate write transaction. This is the supported way comparison handlers persist hit rows and scope rows — do not call `BeginTransactionAsync` directly.

### Write Pattern (in comparison handlers)

```csharp
await _dbContext.ExecuteTransactionAsync(async (ctx, ct) =>
{
    // 1. Re-check library freshness inside the transaction; abort if a
    //    library changed or started syncing since the compare loaded data.
    // 2. Upsert the PlexComparisonState scope row. Existing rows MUST be
    //    queried with AsTracking() because the DbContext is no-tracking;
    //    otherwise CompletedAt updates are silently dropped.
    // 3. Delete old hit rows for the pair, then AddRange the new ones.
    // 4. SaveChangesAsync(ct) — scope LAST so new hits are visible atomically.
}, cancellationToken);
```

Updating an existing `PlexComparisonScopes` row without `AsTracking()` silently drops the `CompletedAt` update under the no-tracking DbContext. Symptom: hit rows update and jobs complete, but browse projection keeps returning stale/`NotCompared` states.

## Ownership Detection

Use the extension methods in `DbSetExtensions.PlexLibrary.cs`:
- `WhereIsOwned()` — library belonging to an owned server
- `WhereIsNotOwned()` — library NOT belonging to an owned server

Both compute ownership as `PlexServer.OwnedOverride ?? (library-owned OR server-owned)`:
1. `PlexServer.OwnedOverride` when set (explicit override wins)
2. otherwise `PlexAccountLibraries.Any(link => link.IsLibraryOwned) || PlexServer.PlexAccountServers.Any(link => link.IsServerOwned)`

## Read Path

### Browse projection

`ApplyComparisonStateCommandHandler` is the single entry point. It groups items by library, resolves which are owned via `WhereIsOwned()`, and routes each library to the matching sub-handler (remote vs owned, by media type). Each sub-handler:

1. Confirms the target library exists.
2. Loads compatible opposite libraries (`WhereIsOwned()` for a remote view, `WhereIsNotOwned()` for an owned view).
3. Queries `PlexComparisonScopes` for current pairs.
4. When no current scope exists, checks `IScheduler.HasActiveJobs(...)` for pending `PlexLibraryComparisonJob` keys and sets `Pending` if any are active; otherwise leaves `NotCompared`.
5. Joins hit tables against page item IDs (using batched ID helpers).
6. Sets `PlexMediaSlimDTO.ComparisonId` per item via `SetComparisonState`.

Movie owned-side projection marks an item `HigherQuality` when any current remote scope has an upgrade hit, else `Owned`. TV adds season/episode `Partial` semantics. Music is the most involved: artist state derives from album/track hit coverage and audio-quality upgrades, producing `Owned`, `Missing`, `Partial`, `HigherQuality`, or `PartialAndHigherQuality` (see `DbSetExtensions.PlexMusicComparison.cs`, which also exposes DB-side projections `QueryComparableMusicLibraries`, `QueryCurrentMusicComparisonScopes`, `ProjectOwnedMusicArtistComparisonStates`, `ProjectRemoteMusicArtistComparisonStates` used by the music browse/query filters).

### Comparison state filter

The overview supports filtering and sorting by comparison state. `PlexMediaSlimDTO.ComparisonId` (the `int` state) is projected through `MusicArtistComparisonCandidateRow.ComparisonId` / `SetComparisonSummary` and the frontend `comparisonState` query parameter (`mediaOverviewStore.setComparisonStateFilter`, `normalizeComparisonState`).

### Details endpoint

`GetMediaComparisonDetailsEndpoint` — `GET /api/PlexMedia/comparison-details/{PlexMediaId}?type=Movie|TvShow|MusicArtist`. Dispatches `GetMovieMediaComparisonDetailsCommand`, `GetTvShowMediaComparisonDetailsCommand`, or `GetMusicMediaComparisonDetailsCommand` and returns `PlexMediaComparisonDetailsDTO` (`plexMediaId`, `state`, `type`, `rows`). Each `ComparisonDetailsRow` carries per-library `state`, `title`, `type`, `ownedQuality`/`remoteQuality`, `ownedAudioQuality`/`remoteAudioQuality`, file IDs, and nested `children` (seasons/episodes, albums/tracks). This replaces the removed synchronous debug endpoints.

## Frontend

### DTO

`PlexMediaSlimDTO` (and `PlexMediaDTO`) carry `comparisonId: number` — the `int` value of `PlexMediaComparisonState`. There is no `isComparisonPending` flag; pending is simply `comparisonId == 2`. `PlexMediaComparisonDetailsDTO` and its rows carry a `state` enum instead.

After changing comparison DTOs, enums or the SignalR-only `LibraryComparisonCompletedDTO`, follow root `AGENTS.md` **API generation** and update the affected browse, details or live refresh consumers.

### Badge rendering

`MediaPoster.vue` renders a `MediaComparisonStateButton` when `supportsComparison` (Movie/TvShow/MusicArtist). `MediaComparisonStateButton.vue` maps the state to an icon/tone: `not-compared`, `owned`, `missing`, `higher-quality`, `pending`, `partial`, `partial-and-higher-quality`, `unknown`. Clicking a badge for a "clickable" state (`Missing`, `HigherQuality`, `Partial`, `PartialAndHigherQuality`) opens the `MediaComparisonDetailsDialog` via `dialogStore.openMediaComparisonDetailsDialog`.

`media-comparison.conversion.ts` provides `getPlexMediaComparisonState(mediaItem)` (maps `comparisonId` → enum), `getPlexMediaComparisonStateFromId`, `getPlexMediaComparisonStateId`, and `translateMediaComparisonState`.

### Live refresh

`backgroundJobsStore` exposes `getLibraryComparisonJobUpdate(JobStatus.Completed)` for `JobTypes.LibraryComparisonJob`. `mediaOverviewStore` subscribes and calls `refreshCurrentMediaDataWhenComparisonCompleted(data)` when a `LibraryComparisonCompletedDTO` arrives, refreshing the current browse data in place.

## SignalR

`LibraryComparisonCompletedDTO { AffectedLibraryIds, MediaType, CompletedAt }` is written into the job's `MergedJobDataMap` on successful completion and serialized by the Quartz job-status extension surface (`Quartz.JobExecutionContext.Extensions.cs`) into the comparison job's status update, which the frontend consumes.

## Key Source Files

### Backend — Write Path
| File | Role |
|------|------|
| `src/Application.Contracts/PlexMedia/Comparison/CompareMoviePlexLibraryCommand.cs` | Movie compare command contract |
| `src/Application.Contracts/PlexMedia/Comparison/CompareTvShowPlexLibraryCommand.cs` | TV compare command contract |
| `src/Application.Contracts/PlexMedia/Comparison/CompareMusicPlexLibraryCommand.cs` | Music compare command contract |
| `src/Application/PlexLibraries/Comparison/Movie/CompareMoviePlexLibraryCommandHandler.cs` | Movie matching, quality comparison, persistence |
| `src/Application/PlexLibraries/Comparison/TvShow/CompareTvShowPlexLibraryCommandHandler.cs` | TV matching, season/episode context matching |
| `src/Application/PlexLibraries/Comparison/Music/CompareMusicPlexLibraryCommandHandler.cs` | Music artist/album/track matching |
| `src/Application/PlexLibraries/Comparison/LibraryComparisonSnapshot.cs` | Library freshness snapshot (abort-if-changed) |
| `src/Application/PlexLibraries/_BackgroundJobs/LibraryComparison/PlexLibraryComparisonJob.cs` | One-shot Quartz compare worker |
| `src/Application/PlexLibraries/_BackgroundJobs/LibraryComparison/Commands/ScheduleAffectedLibraryComparisonJobsCommand.cs` | Pair discovery + job scheduling |
| `src/Application/PlexLibraries/_BackgroundJobs/LibraryComparison/Commands/InvalidateLibraryComparisonJobsCommand.cs` | Delete jobs + results for affected libraries |
| `src/Application/PlexLibraries/_BackgroundJobs/LibrarySync/LibrarySyncJobListener.cs` | Post-sync comparison scheduling hook |
| `src/Domain/Entities/Comparison/PlexComparisonState.cs` | Scope entity |
| `src/Domain/Entities/Comparison/PlexMovieComparison.cs` | Movie hit entity |
| `src/Domain/Entities/Comparison/PlexTvShowComparison.cs` | TV show hit entity |
| `src/Domain/Entities/Comparison/PlexSeasonComparison.cs` | Season hit entity |
| `src/Domain/Entities/Comparison/PlexEpisodeComparison.cs` | Episode hit entity |
| `src/Domain/Entities/Comparison/PlexMusicArtistComparison.cs` | Music artist hit entity |
| `src/Domain/Entities/Comparison/PlexMusicAlbumComparison.cs` | Music album hit entity |
| `src/Domain/Entities/Comparison/PlexMusicTrackComparison.cs` | Music track hit entity |
| `src/Domain/_Shared/Enums/PlexMediaComparisonState.cs` | Projected state enum |
| `src/Domain/_Shared/Enums/PlexMediaComparisonHitState.cs` | Hit state enum |
| `src/Domain/_Shared/Enums/PlexMediaComparisonMatchType.cs` | Match type enum |

### Backend — Read Path
| File | Role |
|------|------|
| `src/Application.Contracts/_Shared/Mappings/PlexMedia/DTO/PlexMediaSlimDTO.cs` | DTO with `ComparisonId` |
| `src/Application.Contracts/PlexMedia/Comparison/ApplyComparisonStateCommand.cs` | Single-entry projection command |
| `src/Application/PlexLibraries/Comparison/State/ApplyComparisonStateCommandHandler.cs` | Ownership + media-type routing coordinator |
| `src/Application/PlexLibraries/Comparison/State/ApplyRemoteMovieComparisonStateCommand.cs` | Remote movie projection (command + handler) |
| `src/Application/PlexLibraries/Comparison/State/ApplyRemoteTvShowComparisonStateCommand.cs` | Remote TV projection |
| `src/Application/PlexLibraries/Comparison/State/ApplyRemoteMusicComparisonStateCommand.cs` | Remote music projection |
| `src/Application/PlexLibraries/Comparison/State/ApplyOwnedMovieComparisonStateCommand.cs` | Owned movie projection |
| `src/Application/PlexLibraries/Comparison/State/ApplyOwnedTvShowComparisonStateCommand.cs` | Owned TV projection |
| `src/Application/PlexLibraries/Comparison/State/ApplyOwnedMusicComparisonStateCommand.cs` | Owned music projection |
| `src/Application/PlexMedia/Comparison/GetMediaComparisonDetailsEndpoint.cs` | Comparison details endpoint |
| `src/Application/PlexMedia/Comparison/Movie/GetMovieMediaComparisonDetailsCommand.cs` | Movie details command |
| `src/Application/PlexMedia/Comparison/TvShow/GetTvShowMediaComparisonDetailsCommand.cs` | TV details command |
| `src/Application/PlexMedia/Comparison/Music/GetMusicMediaComparisonDetailsCommand.cs` | Music details command |
| `src/Application/PlexMedia/Comparison/ComparisonDetailsExtensions.cs` | `GetUncomparedComparisonStateAsync` (Pending vs NotCompared) |
| `src/Data/Queries/GetMovieMediaByTypeCommand.cs` | Movie overview handler (dispatches `ApplyComparisonStateCommand`) |
| `src/Data/Queries/GetTvShowMediaByTypeCommand.cs` | TV overview handler |
| `src/Data/Queries/GetMusicArtistMediaByTypeCommand.cs` | Music overview handler |
| `src/Data.Contracts/Extensions/DbSet/DbSetExtensions.PlexLibrary.cs` | `WhereIsOwned` / `WhereIsNotOwned` |
| `src/Data.Contracts/Extensions/DbSet/DbSetExtensions.PlexMusicComparison.cs` | Music scope/hit query helpers + state projections |

### Backend — Infrastructure
| File | Role |
|------|------|
| `src/Data/ReaparrDbContext.cs` | DbContext; no-tracking default |
| `src/Data.Contracts/Interfaces/IReaparrDbContext.cs` | `ExecuteTransactionAsync` declarations |
| `src/Data.Contracts/Extensions/DbContextConnections.cs` | BusyTimeout=120s, WAL + PRAGMA config |
| `src/Data/Configurations/PlexComparisonStateConfiguration.cs` | Scope EF config |
| `src/Data/Configurations/PlexMovieComparisonConfiguration.cs` | Movie hit EF config |
| `src/Data/Configurations/PlexTvShowComparisonConfiguration.cs` | TV show hit EF config |
| `src/Data/Configurations/PlexSeasonComparisonConfiguration.cs` | Season hit EF config |
| `src/Data/Configurations/PlexEpisodeComparisonConfiguration.cs` | Episode hit EF config |
| `src/Data/Configurations/PlexMusicArtistComparisonConfiguration.cs` | Music artist hit EF config |
| `src/Data/Configurations/PlexMusicAlbumComparisonConfiguration.cs` | Music album hit EF config |
| `src/Data/Configurations/PlexMusicTrackComparisonConfiguration.cs` | Music track hit EF config |
| `src/Domain/_Shared/Extensions/PlexMediaTypeExtensions.cs` | `SupportsComparison()` |
| `src/SignalR.Contracts/DTO/LibraryComparisonCompletedDTO.cs` | Completion notification contract |

### Frontend
| File | Role |
|------|------|
| `src/AppHost/ClientApp/src/components/Common/MediaComparisonStateButton.vue` | Badge icon/tone per state |
| `src/AppHost/ClientApp/src/components/Dialogs/MediaComparisonDetailsDialog.vue` | Details dialog |
| `src/AppHost/ClientApp/src/components/MediaOverview/PosterTable/MediaPoster.vue` | Renders the badge, opens details |
| `src/AppHost/ClientApp/src/components/MediaOverview/MediaFilterMenu.vue` | Comparison-state filter menu |
| `src/AppHost/ClientApp/src/composables/conversion/media-comparison.conversion.ts` | `comparisonId` ↔ enum conversion, labels |
| `src/AppHost/ClientApp/src/store/mediaOverviewStore.ts` | `comparisonState` filter + completion refresh |
| `src/AppHost/ClientApp/src/store/backgroundJobsStore.ts` | `getLibraryComparisonJobUpdate` subscription |
| `src/AppHost/ClientApp/src/types/api/generated/data-contracts.ts` | Generated `PlexMediaComparisonState`, `comparisonId`, details DTOs |

## Tests

- **Unit (backend)** — `tests/UnitTests/Application.UnitTests/PlexLibraries/Comparison/`:
  `ComparePlexLibraryCommandValidation`, `ComparePlexLibraryOwnershipValidation`, `Music/CompareMusicPlexLibraryCommandHandler`, `InvalidateLibraryComparisonJobsCommand`, `LibraryComparisonPublication`, `PlexLibraryComparisonJob`, `ScheduleAffectedLibraryComparisonJobsCommand`, and `State/Apply*` (all six sub-handlers plus the coordinator).
- **Unit (backend, details)** — `tests/UnitTests/Application.UnitTests/PlexMedia/Comparison/`: `GetMediaComparisonDetailsEndpoint`, `GetMediaComparisonDetailsScope`, `Movie/GetMovieMediaComparisonDetailsCommandHandler`, `Music/GetMusicMediaComparisonDetailsCommand`, `TvShow/GetTvShowMediaComparisonDetailsCommandHandler`.
- **Unit (queries)** — `tests/UnitTests/Data.UnitTests/Queries/MediaByTypeQueries.ComparisonSorting.UnitTests.cs`; `tests/UnitTests/Application.UnitTests/MigratedBackgroundJobs/LibrarySync/Commands/RefreshLibraryMedia/ByType/RefreshPlexMusicLibraryCommand.ComparisonReuse.UnitTests.cs`.
- **Base test helpers** — `tests/BaseTests/_Shared/BaseUnitTest/BaseUnitTest.Comparison.cs`.
- **Integration** — `tests/IntegrationTests/IntegrationTests/Application/PlexLibrary/RefreshLibraryMedia/MusicComparison.IntegrationTests.cs`.
- **Frontend unit** — `src/AppHost/ClientApp/tests/nuxt/...`: `components/media-comparison-details-dialog.test.ts`, `components/media-overview/music-comparison-surfaces.test.ts`, `stores/media-overview-store/comparison-completion-refresh.test.ts`, `stores/media-overview-store/music-comparison-filters.test.ts`.
- **E2E (Playwright C#)** — `tests/EndToEndTests/BrowserOnly/`: `ComparisonTests.cs` (movie and TV), `MusicComparisonTests.cs` (music).

## Troubleshooting Comparison Badges

### Trace the API payload

Use existing request evidence or, for requested browser checks, `reaparr-frontend` **Browser Verification**. Check the `/api/PlexMedia` request scope and the target row in `mediaList[]` (server, library, rating key, ID and `comparisonId`). If the request is correct but the payload is wrong, trace projection and comparison data before changing Vue or Pinia.

### "Everything Shows NotCompared"

1. **Check scope exists**: a `PlexComparisonScopes` row for the pair with `MediaType` `Movie`, `TvShow`, or `MusicArtist`. A missing scope means comparison has not completed (or was invalidated).
2. **Check invalidation**: `InvalidateLibraryComparisonJobsCommand` deletes scope + hit rows when a library's ownership, enabled state, or content changes. If the library was touched since the last comparison, the scope is gone and items stay `NotCompared` until the next job completes.
3. **Check `Pending` vs `NotCompared`**: if a scope is absent but `IScheduler.HasActiveJobs(...)` finds an active `PlexLibraryComparisonJob`, items should be `Pending` (spinner). `NotCompared` with no active job means no comparison is scheduled.
4. **Check projection path**: single-library overview requests go through `ApplyComparisonStateCommandHandler`. Confirm the sub-handler actually sets `ComparisonId`.

### "Item Exists In One Owned Library But Shows Missing"

Expected remote-library semantics: `Owned` if any current owned library has a same-or-better hit; `HigherQuality` if any current owned-library hit is `HigherQuality`; `Missing` only if zero current owned libraries have hits.

Debug with SQL/data checks:
1. Find the remote and owned media rows in `PlexMovie` / `PlexTvShow` / `PlexMusicArtist` by `Title`, `SearchTitle`, library ID, or Plex keys.
2. Check the relevant comparison hit tables for rows matching `RemotePlexMediaId`, `OwnedPlexMediaId`, `RemotePlexLibraryId`, and `OwnedPlexLibraryId`.
3. Remember `PlexMediaComparisonHitState.Matched = 0` and `HigherQuality = 1`; `Matched` means owned/equal quality, not a failure.
4. Aggregate across all current owned library scopes. Do not mark `Missing` just because one of several owned libraries lacks the item.

### "Everything Shows Missing"

1. **Check hit rows**: missing is an anti-join result; there are no stored "missing" hit rows. Verify the compare handler produced hit rows for the pair.
2. **Check the details endpoint**: `GET /api/PlexMedia/comparison-details/{plexMediaId}?type=...` returns the exact per-library matches; use it to see which owned libraries (if any) produced hits.
3. **Check projection aggregation**: remote projection must group hits by remote media ID and only set `Missing` when that group is absent.
4. Check the client uses the current generated comparison contract, not a stale enum or a separate pending flag.

## Common Mistakes

- Calling `BeginTransactionAsync` directly — bypasses the supported `ExecuteTransactionAsync` write path.
- Using raw SQL/bulk insert helpers that bypass the write path — use `AddRange` + `SaveChangesAsync` inside `ExecuteTransactionAsync`.
- Using the raw `VideoQuality` enum for comparison — use `VideoQuality.ToId()`.
- Forgetting scope freshness: a scope row is only meaningful if the libraries have not changed since comparison. Content changes trigger `InvalidateLibraryComparisonJobsCommand`, which removes the scope; comparison aborts (via `LibraryComparisonSnapshot`) if a library changes or starts syncing mid-run.
- Not deriving Missing via anti-join — there is no "Missing" hit row. Remote-library Missing = remote media with no matching hit in any current owned-library scope.
- Aggregating Missing per owned target — wrong for remote browse. Any current owned-library hit prevents Missing; `HigherQuality` still wins over `Owned` when any hit is an upgrade candidate.
- Updating scope before inserting hit rows — scope goes LAST for atomic visibility.
- Updating an existing scope row without `.AsTracking()` — the no-tracking DbContext silently drops the `CompletedAt` update.
- Running comparison during normal browse — comparison is background-only (there is no synchronous run endpoint).
- In tests, adding entities to one `IDbContext` instance and saving on another — `BaseUnitTest.IDbContext` returns fresh contexts.
