---
name: reaparr-database-performance
description: Use when changing or reviewing Reaparr SQLite data access and persistence — EF Core context ownership, transactions and bulk writes, projections, SQLite parameter limits, global query filters, index/query-plan design, or any database performance claim. Load this after reaparr-backend for data-access performance work under src/Data, src/Data.Contracts, and the sync/query/CRUD commands that persist media, downloads, integrations, and snapshots.
---

# Reaparr Database Performance

Load `reaparr-backend` first. It owns **Persistence** (EF vs manual SQL), **EF Core migrations**, cancellation, and verification. Root `AGENTS.md` owns the settled backup-before-reset startup policy. For overview publication load `media-overview-cache`; for comparison hit projections load `reaparr-media-comparison`.

For a **review**, including a single transaction or query, also use `reaparr-code-review`. Establish what the previous implementation guaranteed and report the verdict without changing code.

## Start with the operation

Trace the request or job through the materializing query and its consumers. Identify the expected volume, authorization scope, order and result shape. For a slow write distinguish waiting to acquire the database from time spent holding it. A slow request concurrent with a large delete need not be executing a slow query itself.

- `src/Data.Contracts/Extensions/DbContextConnections.cs` owns connection settings, busy timeout, WAL setup, initialization, per-connection pragmas and natural-sort collation. Don't scatter tuning in handlers. Plan around one SQLite writer across unrelated features; WAL is not a guarantee against contention.
- `src/Data/_Shared/Config/Autofac/DataModule.cs` registers contexts per dependency. Use the injected context for a unit of work and `IReaparrDbContextFactory` for independent background operations. Don't share a context between concurrent tasks, or assume a dispatched command participates in its caller's transaction. Use the context passed into the transaction delegate.
- Reads default to no tracking. Don't add `.AsNoTracking()`. For tracked edits load with `.AsTracking()` and save on that same context, or use the established targeted update. Verify persisted results on a fresh context; a mutated object isn't proof of a write.

## Transactions and bulk writes

1. **Name the invariant.** Which specific partial result would violate the contract? Multiple calls alone are not a reason for an explicit transaction. Keep unrelated reads, network, ranking, mapping and notifications outside the writer lock. Put decisions that must still hold at commit inside the atomic operation or its predicate.
2. **Guard only relevant state.** Identify rows by primary key. Add a state or revision predicate only when a competing change would invalidate the write. Check affected rows before announcing success. Distinguish stale work from a write failure, and avoid comparing entire snapshots.
3. **Choose replay deliberately.** In `src/Data/ReaparrDbContext.Transactions.cs`, `ExecuteTransactionAsync` can retry a busy/locked operation once. The delegate can run again: check side effects, generated IDs and mutated inputs. `ExecuteTransactionOnceAsync` avoids replay. The acquisition-timeout overload limits acquisition, not the whole body, and translates lock failures separately from cancellation. A normal return from the delegate leads to commit; a returned failure value isn't a rollback signal. Don't add independent retries, graph repair or tracker clearing to mask non-replayable work.
4. **Match writes to volume.** Return probe observations to the caller; update a single row directly or persist a batch together. Use `ReaparrDbContext.Operations.cs` for bulk insert/update, a fresh `BulkConfigPreset.Default` per operation (the library mutates options), and `BulkDeleteByIdsAsync` for batched primary or foreign keys. Batching is neither a reason for an extra transaction nor a guarantee of atomicity across batches.

## Query shape and large libraries

- Keep filtering, projection, aggregation and ordering translatable until the intended materialization point. Trace each fetched column to a consumer; don't load graphs to compute counts. See `GetMediaTotalsAsync` in `src/Data.Contracts/Extensions/DbSet/DbSetExtensions.PlexLibrary.cs` and the paged handlers in `src/Data/Queries`. Preserve collation, stable tie breaks, null handling, count and page boundaries. An explicit one-pass rollup can be simpler than several scans.
- **Don't send a library's entire ID collection back as one predicate.** Prefer the existing database-side server/library or pair scope. Enrich only the returned page when the extra data cannot affect filtering, grouping, totals or ordering. Check equivalent movie, TV and music paths, not just the failing frame.
- For genuinely external sets use `DbContextExtensions.IdBatches.cs` under `src/Data.Contracts/Extensions/DbContext/` and the shared `SQLITE_IN_CLAUSE_BATCH_SIZE` in `DbContextExtensions.BulkDelete.cs`. This is a project budget, not a universal SQLite limit. Account for other predicates and simultaneous lists. `ToListInIdBatchesAsync` concatenates batches, not globally sorted pages; `ToHashSetInIdBatchesAsync` deduplicates, and `ToDictionaryInIdBatchesAsync` rejects duplicate keys. Don't page each batch independently.
- Verify against SQLite with empty, boundary and multi-batch inputs where relevant. Include matching rows on either side of a boundary, unrelated libraries, ties and duplicates. Compare values, order, totals and missing rows, not merely successful execution.

## Global query filters

`ReaparrDbContext.OnModelCreating` registers named global query filters — do not add or remove them without tracing every caller and the recovery path:

- `PlexServer`: `"IsEnabled"` (`IsEnabled || Id == RecoveryServerId`) and `"DeletionState"` (`DeletionState == Active || (Recovering && Id == RecoveryServerId)`).
- `PlexLibrary`: `"IsEnabled"` and `"DeletionState"` (the latter navigates `PlexServer.DeletionState`, with the same recovery escape hatch).

`RecoveryServerId` reads `PlexServerRecoveryScope.CurrentServerId` (`src/Domain/Entities/Plex/PlexServerRecoveryScope.cs`), an `AsyncLocal` scope entered only by the awaited resync (`RestorePlexServerMediaCommand`). It exists so the recovering server — and its disabled libraries — stay visible to its own resync, including nested commands with their own contexts. Preserve it.

Bypass is **named and partial** where possible:

- For disabled-but-active rows bypass **only** `IsEnabled` with `IgnoreQueryFilters(["IsEnabled"])`. Disabling `DeletionState` instead would expose a different population. Reserve a full bypass for an operation such as administrative restore that explicitly needs both; constrain its target.
- Trace the actual query roots and navigations. A dependent row queried without its server is not proof that the server filter was applied. See `DbContextExtensions.DownloadSnapshot.cs`: disabled photos have an exception, pending deletions do not. Verify affected read and write paths, recovery isolation and settings after recovery.

## Publication, indexes and evidence

- For `ReplaceOverviewSnapshotAsync`, check the staging, unchanged and empty paths separately. Parents may disappear between staging and publication. Resolve surviving parents at publication, not from a stale list. Follow `media-overview-cache` for the full protocol.
- Name the hot query before adding an index. Inspect the actual SQL, bound predicates, collation, join order, sort and existing `src/Data/Configurations/` indexes. For example, a library-leading rank index helps a different access pattern than a title prefix search. Where available use a read-only SQLite query plan on representative data; compare scans, index searches and temporary sorts. Include write cost. A new index definition isn't proof the query uses it.
- Compare like workloads and data distributions. Report the available baseline and relevant deltas: round trips, rows read or written, allocations, elapsed time and transaction wait versus hold. Preserve transaction diagnostics. Use a small representative measurement rather than rerunning a reported slow sync. Label unmeasured expectations and prefer the simpler query without evidence of benefit.
