---
name: reaparr-backend
description: Use when doing any Reaparr backend work under src excluding ClientApp, internal OpenAPI export, TypeScript API client generation, backend tests, backend configs, C# code, FastEndpoints, EF Core, Quartz jobs, SignalR, command handlers, unit tests, integration tests, backend architecture, or backend reviews. This skill must always load before any narrower backend skill.
---

# Reaparr Backend

Load this first for backend code, tests, architecture, configuration and reviews (`src/` except ClientApp, `tests/`, backend project files and generated API surfaces). For ClientApp also load `reaparr-frontend` before inspecting the client. Follow root `AGENTS.md` for service lifecycle, effective configuration and instruction maintenance, and global instructions for permissions and tool selection.

## Before writing or reviewing code

1. **Name the behavior and its owner.** Trace a real request, job, or event to the point that already has the data and decides the outcome. Read the nearest maintained example and its tests. Prefer changing that operation over adding a second path. If the user rejected or reverted a design, do not recreate it under another name.
2. **Make the smallest complete change.** Check equivalent paths (media families, overloads, single and batch operations) for the same defect. Fix the shared cause and cover affected consumers, not just the first stack frame. Leave unrelated paths alone. Remove obsolete code and migrate callers rather than adding compatibility glue for an internal change.
3. **Challenge each addition.** What reachable case requires this branch, query, field, lock, migration, or dependency? What breaks without it? Check existing validation, dispatch, persistence and recovery first. If the only answer is speculative misuse or future flexibility, leave it out. For real concurrency risks, identify the competing operations and the invariant before choosing synchronization.
4. **Check the result from the consumer's side.** Follow success, cancellation and failure through the changed boundary. Verify the intended state or payload, preserved diagnostics and absence of unintended work. A successful enqueue is not a completed job; a green test on one media type is not evidence for the others.

## String ordering

- Leave ordinary LINQ sorting and string equality on their established .NET defaults; do not scatter explicit comparers merely to silence culture-sensitive warnings.
- Use the existing `OrderByNatural` / `OrderByNaturalDesc` helpers for media-title ordering that needs case-insensitive numeric-aware sorting; these centrally use `StringComparison.OrdinalIgnoreCase.WithNaturalSort()`. Use that comparer directly only for a specialized ordering chain that the helpers do not cover, such as `ThenBy`.
- Preserve deliberate canonical identity/fingerprint ordering and existing equality/hash semantics. Keep database `IQueryable` ordering provider-translatable and reuse established natural-sort collation where the query contract requires it; do not materialize early just to apply a comparer.
- Keep MA0002 disabled and culture-sensitive ordering inspections off under this policy; EditorConfig configures diagnostics, not a process-wide runtime comparer. Do not introduce analyzer projects or wrappers to manufacture a global default.

## Vertical-slice structure

Application endpoints are organized by operation, not grouped into product-level aggregate files.

- Put each endpoint operation in its own descriptively named folder under the relevant feature/product area.
- Keep the endpoint, its request/response contracts, and its validator in that operation's endpoint file unless the existing slice uses separate files.
- A C# endpoint file must declare only one FastEndpoints endpoint class.
- Never create aggregate files such as `SonarrIntegrationEndpoints.cs`, `RadarrIntegrationEndpoints.cs`, `ManagementEndpoints.cs`, or any other `*Endpoints.cs` file containing multiple endpoint operations.
- When adding related detail, setup, and delete operations, create sibling slices such as `GetSonarrIntegration/`, `SetupSonarrIntegration/`, and `DeleteSonarrIntegration/` rather than grouping them by product in one file.
- Before creating files, inspect the nearest existing endpoint siblings through native repository tools and match their folder/file organization.

Generic minimal-file or DRY guidance must not override this structure. In Reaparr, the operation is the vertical slice.

**Forbidden: shared static methods on handlers or endpoints.** Never expose a helper on a command handler or endpoint for another operation to call. Never call another handler's or endpoint's static methods. Dispatch the existing command through `ICommandExecutor` and use its result directly. Keep operation-specific logic inline or private to its owner. Do not move a forbidden helper into a mapper, enricher, or wrapper just to bypass this rule.

## Endpoint contracts and readability

Review the slice from the endpoint file first: the reader should be able to follow the request, validation, operation, and response without opening helpers that merely forward calls or hide the payload.

- Give each operation its own request DTO. Reuse an established response DTO when returning the same resource representation.
- Mark every initializable DTO property `required`, including nullable properties and those with default initializers. Nullability describes whether a value may be absent, not whether the caller can omit the assignment. Explicitly assign `null` for unavailable facts or an empty collection for a known empty result. Leave derived getter-only properties computed.
- Validate request shape and input rules once at the boundary. Keep runtime decisions in the handler: loading a requested resource, checking its current state, and handling dependency failures. Do not turn a complete-input operation into a partial override with a lookup and fallback. A draft check uses the submitted values; an operation on a saved resource takes its ID and uses the stored values.
- Keep straightforward orchestration and payload construction in the endpoint. Use the library's native API directly: if it accepts a request object and serializes it, pass the object instead of manually serializing it or adding a forwarding wrapper. Explicitly encode a field only when the wire contract requires it, such as JSON carried inside a string field.
- Prefer small, readable duplication over a shared helper that makes an operation harder to follow. Extract a genuinely shared rule or policy when it must stay consistent across callers, or a domain capability with its own behavior. Do not add a service, interface, handler, or wrapper just to move endpoint code elsewhere.

## Secondary Skill Routing

Load this skill first, then load narrower skills when the task matches. When editing or creating backend unit tests under `tests/UnitTests/`, `reaparr-backend-unit-tests` is mandatory, even if the production code being tested lives in a tooling project such as `tools/Build`.

| Task | Load next |
| --- | --- |
| Diff, commit range, regression or simplicity review | `reaparr-code-review` |
| SQLite reads, writes, transactions, migrations, filters, indexing or performance | `reaparr-database-performance` |
| Download admission, actions, queues, progress, file moves, recovery and lifecycle events | `reaparr-download-lifecycle` |
| Command records, handlers, validators, command dispatch, `ICommandExecutor` | `reaparr-command-handler-patterns` |
| Direct Plex.tv or Plex Media Server requests, wire data, or their callers and tests | `reaparr-backend-plex-api` |
| Backend telemetry, exception capture, PostHog ingestion, log or trace correlation | `reaparr-backend-telemetry` |
| Backend unit tests under `tests/UnitTests/` | `reaparr-backend-unit-tests` |
| Backend integration tests under `tests/IntegrationTests/` | `reaparr-backend-integration-tests` |
| Diagnosing and repairing failing backend tests | `reaparr-fix-back-end-tests` |
| Compiler, analyzer or Rider warning cleanup | `reaparr-backend-warnings-autofix` |
| Comparison scheduling, matching and browse state | `reaparr-media-comparison` |
| Media overview snapshots, invalidation and rebuilds | `media-overview-cache` |
| Sonarr or Radarr integration and public compatibility APIs | `reaparr-sonarr-integration` or `reaparr-radarr-integration`; both for shared changes |
| Desktop packaging, publishing and `tools/Build` | `reaparr-desktop-build` |

Use available framework skills for gaps in .NET, EF Core, FastEndpoints, Quartz, SignalR or TUnit mechanics, not to override Reaparr policy.

## Backend Architecture Map


| Area | Role |
| --- | --- |
| `src/AppHost` | Application host, startup/configuration, Autofac composition, FastEndpoints registration, SignalR setup, generated API surface, frontend hosting boundary |
| `src/Application` | Use cases, command handlers, feature-owned `_BackgroundJobs`, Plex download flows and API-facing behavior |
| `src/Application.Contracts` | Cross-project commands, DTO contracts, request/response types consumed outside implementation assemblies |
| `src/Domain` | Domain entities, shared abstractions, FastEndpoints command executor abstractions, domain services and shared primitives |
| `src/Data` | EF Core contexts, persistence configuration, migrations/seeding, database-specific behavior |
| `src/PlexApi` and contracts | Plex API clients, DTOs, and translation around Plex server/library/media operations |
| `src/Data.Contracts` | Context interfaces, query extensions, persistence DTOs and mappers shared with consumers |
| `src/Identity` and contracts | Authentication context, migrations and identity services, separate from the media database |
| `src/External` and contracts | External downloader integration, including DASH tooling |
| `src/SignalR` and contracts | Download, progress, notification and log hubs, client interfaces and DTOs |
| `src/FluentResults` and `src/FluentResultExtensions` | Local result implementation and Reaparr logging, status and error conversions |
| `src/Environment` | Build metadata, runtime identity and paths |
| `src/FileSystem` | File and path abstractions, filesystem-side media/download behavior |
| `src/Settings` | Strongly typed settings and configuration models |
| `src/Logging` | Serilog/logging support |
| `src/PublicAPI` and contracts | Indexer and download-client compatibility endpoints and protocol definitions; distinct from integration settings in `Application` |
| `tests/BaseTests` | Shared unit/integration test infrastructure, seed data, fake Plex data, mock filesystem/http helpers |

## Core Backend Patterns

### Cohesive APIs and minimal inputs

- Keep interfaces and implementations organized by domain responsibility. When a single service intentionally spans categories, use matching category-specific partial interface and implementation files; keep shared lifecycle and infrastructure separate. File organization alone does not justify new services, dependencies, or forwarding layers.
- Adapt consumer signatures to the facts the owning operation already produces. When an existing typed report is the agreed payload, pass that report directly; use typed overloads for different report types rather than extracting scalar arguments and rebuilding it. Use scalars when only those values are needed. Preserve native types and existing project boundaries.
- Derive fixed values inside the owning implementation. Callers should not supply an operation's predetermined status, event type, severity, reason, or redundant identity fields. Distinct names are justified only when they identify distinct required entities, not as aliases for the same value.
- Hook notifications and telemetry into the existing dispatcher, listener or completed report where all relevant paths converge. Let the consumer classify the outcome. For example, use the download status dispatcher rather than adding intent flags to every download client. If a fact is missing, agree on a smaller payload instead of adding queries, parallel counters, snapshots or producer state solely to reconstruct it.
- Reuse the domain type internally; map to wire DTOs at the boundary. Prefer a named record for a complex tuple returned across methods. Keep aliases and finite value mappings with the existing enum or lookup, not in a second switch at each caller.
- Separate admission from delivery. Queue-only admission stays synchronous; use async only for actual awaited work. When enrichment is explicitly required, keep it in the consumer and await it before queueing. Preserve failure isolation without adding detached tasks or blocking callbacks.
- After changing a signature, migrate every caller and affected test, then remove obsolete input records, projections, and compatibility overloads. Preserve external payload contracts unless a contract change was explicitly agreed. Necessary internal state and transport types are not prohibited by the preference for minimal caller-facing inputs.
- Preserve the owning report's semantics and counts, including zeros and physical rebuild counts. Forward a report unchanged only when its fields are approved for that external contract; do not change the report to manufacture notification semantics. Publication conditions come from the agreed contract, not assumptions about event names: “every successful sync” includes forced and unchanged runs, while failed or cancelled operations provide no successful report.

### Comments

- Preserve existing comments that are still valid, including during refactoring and simplification. Do not remove them merely to shorten the code or diff.
- Maintain comments alongside their code: move them with the relevant logic and update them when behavior changes. Remove a comment only when it no longer applies.
- Add useful comments that explain intent, invariants, ordering, cancellation semantics, or other non-obvious behavior.
- Document non-obvious method and property contracts with XML summaries, especially derived fields, units, ownership and side effects. Preserve useful documentation when moving or simplifying logic.

### Validate at boundaries; trust internal contracts

- Validate command/request inputs in their validators. Validate external response data at the ingestion boundary before passing it into application workflows.
- After validation, handlers and internal helpers consume the established contract. Do not repeat null, range, identity, collection, or scope checks already guaranteed by that contract.
- Normalize external representations once at the owning boundary. Internal callers use the normalized representation without repeating normalization or adding fallback values for states the contract excludes.
- Incoming mapped entities have clean generated database IDs. Assign persisted IDs when matching existing rows and assign relationships when writing them; do not reset IDs or repair reused entity graphs defensively.
- For independent batch records, discard invalid records at ingestion when the operation permits partial acceptance, then process the valid records. Invalid command context still fails validation.

### Plex API authority

- A fresh Plex API response that completed successfully and passed boundary validation is always authoritative. Treat it as the source of truth exactly as received, including an empty collection: if Plex reports that everything is gone, reconcile persistence accordingly and remove stale records. Never second-guess a valid response by comparing it with stored data, issuing a confirmatory request, or retaining stale records because the change seems surprising.
- A failed, cancelled, malformed, or explicitly incomplete retrieval is not an authoritative snapshot. Never convert it to an empty inventory or use it for destructive reconciliation; preserve existing data and follow the normal failure handling.
- Keep checks that implement actual behavior: create versus update, timestamp changes, missing stored records, authorization, ownership, concurrency conflicts, and cancellation. These are not duplicate input validation.
- Add defensive handling only for a reachable failure demonstrated by the contract, current callers, or observed behavior. Hypothetical misuse is not a requirement.
- When an internal invariant is violated, fix its producer or boundary validation. Do not conceal the violation with silent defaults, skipped work, or graph repair.

### Endpoints

- Match existing FastEndpoints inheritance: `Endpoint<TRequest, TResponse>` or `EndpointWithoutRequest<TResponse>`, as appropriate for the operation.
- Reaparr has no project-local `BaseEndpoint<,>` requirement; do not introduce a wrapper just to satisfy guidance.
- Dispatch an existing command through `ICommandExecutor` when it owns the use case. Do not introduce a command solely to move a straightforward endpoint operation out of sight.

### Internal OpenAPI and TypeScript client

- When an internal route, request, response, enum or schema transformer changes the generated client, follow root `AGENTS.md` **API generation** and update affected consumers in the same change. This includes SignalR-only contracts registered by `OpenApiAddExtraTypes`. Changes confined to the separate public API do not feed this client.
- Keep AppHost's `--export-internal-openapi` mode on the same service registrations, `MapReaparrEndpoints` mapping and named `internal` document as the HTTP endpoint. Export must work without creating settings files, initializing databases, starting hosted services or binding a port. `Startup.OpenApi.UnitTests.cs` compares the export with the HTTP document in process.
- FastEndpoints constructs endpoints during route discovery. Defer dependencies that need a running application until the request needs them, as the desktop update endpoints do with `Lazy<UpdateManager>`.

### Constructors

- Always declare explicit constructors for backend classes and structs, including parameterless constructors when no dependencies are required.
- Use traditional constructor declarations inside the type body rather than primary constructors. Assign injected dependencies to explicit fields or properties in the constructor body.

### Dependency Injection

- Autofac modules use `*Module : Module`.
- Register modules through the existing AppHost composition path.
- Prefer existing services and abstractions before introducing new ones.

### Enums and mapping

- Use enums for finite domain values, states, modes, and categories. Always prefer an existing enum over magic string literals; translate external strings at the integration boundary.
- Use an explicit `switch` statement or expression to dispatch by enum, media type, integration or other finite category. Name each supported operation; never use an `if` chain, ternary or catch-all to select a concrete operation. Ordinary boolean guards are fine.
- Put DTO and external-model conversion methods in dedicated mapper classes, never in endpoints, handlers or DTOs. Keep each mapper single-purpose with direct, predictable assignments. The calling operation owns orchestration and error handling.
- Keep filtering, validation, querying, enrichment, deduplication, logging, side effects, and business rules outside mappers.

### Persistence

- EF Core access goes through project contexts/factories and existing repository/service patterns.
- Always prioritize EF Core APIs and LINQ over handwritten SQL for queries and updates. Use manual SQL only when EF Core/LINQ cannot express the required operation or a demonstrated performance requirement justifies it; explain the necessity before introducing it.
- When manual SQL is necessary, interpolate property-based identifiers with `nameof(Entity.Property)` rather than hardcoding property names. Respect explicit database column mappings and quote identifiers appropriately; `nameof` is not a substitute for a differently mapped column name. Keep runtime values parameterized through the existing EF Core SQL APIs, never concatenated or embedded into SQL text. Identifier interpolation must remain separate from value parameterization.
- Load `reaparr-database-performance` for query shape, tracking, concurrency and atomicity decisions. Keep response-only values out of the schema.

### EF Core migrations

**Never create, regenerate, edit, remove or squash an EF Core migration without explicit user approval for that specific operation.** This includes temporary migrations and changes to designer files or model snapshots. Approval to implement a feature, fix a bug, change the model or resolve a pending-model warning is not migration approval. If a migration is needed, explain the schema change and why it is necessary, then ask and wait for approval before touching migration files or running migration generation tools.

- Use the .NET tools MCP `dotnet_ef` with `MigrationsAdd`, the active worktree, owning project and correct context (`ReaparrDbContext` versus `AuthDbContext`). Do not hand-author schema migrations or snapshots.
- A generated migration's `Up` or `Down` method may be manually extended with reviewed `migrationBuilder.Sql(...)` statements only for deterministic data backfills or transformations that EF Core cannot generate. Keep schema operations, designer files, and model snapshots generated-only.
- For authorized migration removal use `dotnet_ef` with `MigrationsRemove`, not manual file deletion. Follow the settled SQLite startup recovery policy in root `AGENTS.md`.
- Inspect the generated migration and any allowed SQL backfill edit. For requested migration validation, cover changed models, configuration and migrations; test backfills on both an upgrade from the preceding schema and a fresh database.

### Background Jobs

- Quartz jobs use `IJob` and should be marked `[DisallowConcurrentExecution]` when concurrent execution is unsafe.
- Follow the feature's existing key, group and typed payload. Use the scheduler and `Quartz.*.Extensions.cs` helpers in `src/Application/_Shared/Extensions/` for scheduling, required payloads and trace propagation. Check job type mapping and payload serialization when adding a visible job.
- Dispatch existing commands through `ICommandExecutor`; keep scheduling, queue ownership and lifecycle transitions with the job. Check what happens if scheduling fails: a persisted sync queue can survive a missed wake-up, whereas `DeletePlexServerJob.RequestAsync` conditionally restores its previous state. Do not copy one policy to the other.
- Use `SetResult` or the cron payload helper as appropriate. `AllJobListener` publishes lifecycle status via `BackgroundJobTerminalOutcome`; do not emit a second terminal event or infer durable completion from a scheduler callback alone. Check cancellation, failure and successful completion separately.
- Contain failures and consume failed results with `LogIfFailed()` per **Result Handling**. Preserve the distinction between internal error detail and the generic Quartz report summary; see `tests/UnitTests/Application.UnitTests/BackgroundServices/Quartz/BackgroundJobTerminalOutcome.UnitTests.cs`.

### Realtime

- Check the initial response before extending frequent progress messages. Send stable identity and metadata once with the resource; keep ticks to changing values unless a consumer needs otherwise. Do not add a parallel lookup when the resource can carry the field directly.
- Verify patches preserve stable fields and a new snapshot reconstructs them. Use the owning dispatcher or hub service from application code; choose the narrowest correct client target inside the hub implementation.

### Logging

- Use Serilog `ILogger` according to existing conventions.
- For command handlers and services, prefer assigning contextual loggers with `log.ForContext<T>()` when that is the local pattern.
- Every `_log` usage must include `.Here()` before the log-level call.
- Preserve existing logging during refactoring, simplification, and optimization unless the user explicitly requests its removal. Move each diagnostic with its code, keeping its severity, structured fields, exception and caller context. A progress update, telemetry event or possible caller log is not a replacement.
- Log every new failure at its origin: `return Result.Fail("...").LogError();`. Use `.LogIfFailed()` for cancellations, status-bearing results and failures captured by `Result.Try`. Never assume a caller will log the result. Preserving diagnostic context takes priority over avoiding duplicate logs.
- When consuming an unexpected failure at a best-effort boundary, record a diagnostic rather than swallowing it. If exception details may contain secrets or payloads, log only safe context; expected shutdown cancellation is not a failure.

## Result Handling

Reaparr uses `FluentResults` as the normal error boundary for commands, jobs, services, and other fallible backend operations. Preserve the distinction between success, cancellation, expected domain failures, and unexpected failures.

### Mandatory result-first flow

This is the required backend standard, not a preference:

1. Call result-returning operations directly and propagate their original result. `ICommandExecutor.Send` already converts command exceptions into failed results; do not wrap it in another `Result.Try`.
2. Stop unsuccessful work with one `IsCancelledOrFailed` guard. Convert with `.ToResult()` only when the enclosing return type requires it:

```csharp
var accountsResult = await dbContext.GetPlexAccountsWithAccessAsync(serverId, cancellationToken);
if (accountsResult.IsCancelledOrFailed)
    return accountsResult.LogIfFailed().ToResult();
```

3. Use `LogIfFailed()` when receiving or consuming an unsuccessful result. A pure forwarding layer may pass through a result already logged at its origin; this is not permission to remove existing logs. Preserve original errors, exceptions, metadata, and successful payloads; do not manufacture replacement results for telemetry.
4. Use `Result.Try` only at a necessary exception-to-result boundary around work that can actually throw and is not already contained. Keep that boundary at its existing owner; an outer boundary already covers its internal calls.

```csharp
var persistenceResult = await Result.Try(() => UpdateQueueItemAsync(status));
persistenceResult.LogIfFailed();
```

5. Manual `try/catch`, catch/rethrow, and outer exception-holder variables are prohibited in new or rewritten result-based backend flow. Use the native `Result.Try` exception handler when specific exception translation is necessary, retaining the original exception as `ExceptionalError` or an error cause. If existing result facilities cannot preserve required framework exception propagation, explain the concrete limitation and obtain explicit approval before introducing a manual catch.
6. Keep code flat and minimal. Do not replace catches with redundant `Result.Try` wrappers, new orchestration/callback APIs, classifier helpers, or bookkeeping state. Use `using`/`await using` for resource lifetimes.

Preserve caller cancellation versus unexpected timeout/failure semantics, persisted outcomes, and cleanup ordering. Distinct branches are justified when they perform different business actions—not merely to repeat the same failure guard. Result handling does not authorize additional validation, fallbacks, retries, or transactions.

Read `.Value` only after establishing success. Propagate handled cancellation as a result, not `ThrowIfCancellationRequested()`. For callbacks without a result return, log with `LogIfFailed()` and exit cleanly. This preserves warning severity for cancellation, HTTP 408 and `PlexServerOfflineError` and error severity for other failures.

### Result composition and propagation

- Use `Result.Merge(...)` for independent result-producing operations, then apply the same `IsCancelledOrFailed`/`LogIfFailed()` guard to the merged result.
- Do not replace structured errors with only `error.Message`; retain `ExceptionalError`, HTTP/status metadata, and domain error types.
- Use existing `ResultExtensions` helpers for validation, not-found, conflict, timeout, and other expected failures so API metadata remains intact.
- For best-effort work that intentionally continues after failure or cancellation, call `result.LogIfFailed()` without introducing an early return.
- When using `Result.Try`, inspect its returned result. Do not assume wrapping an operation is sufficient by itself.
- Before finishing, account for every removed logging call in the diff and verify that each new failure path logs at its origin, including early returns.

### Cancellation-token use with Results

Pass the caller's token through async work for which cancellation is useful, including long-running EF Core queries, scheduler calls, command/event dispatch, SignalR calls, HTTP calls, file operations, and delays. Cancellation must be observable by cancellable work, but once represented as a cancelled `Result`, propagate it as a result rather than throwing.

- **Use cancellation where it can meaningfully stop work.** For very quick, bounded operations, prefer explicit `CancellationToken.None` at async calls that accept a token. This includes straightforward indexed key/scalar lookups (`FirstOrDefaultAsync(...)`, `SingleOrDefaultAsync(...)`, `FindAsync(...)`, `AnyAsync(...)`), small filtered database reads, and trivial local operations where interrupting midway provides no practical benefit. Use a tokenless overload only when no token parameter is available.
- **Keep trivial call chains token-free.** Do not add or thread `CancellationToken` parameters through internal helpers solely to forward them to these quick operations, and do not add cancellation checks around trivial synchronous work. Retain parameters required by framework/interface contracts, but use `CancellationToken.None` for the quick operation itself.
- **Judge actual cost, not method names.** `FirstOrDefaultAsync` can still execute an expensive query; `Where` only builds a query until execution. Consider filtering, indexing, data volume, and the complete operation. Continue propagating the caller's token for expensive queries, substantial projections, batch workflows, long-running I/O, and writes or transactions where cancellation is useful and safe. A sequence of quick calls can still form a long-running workflow that needs cancellation between units of work.

`CancellationToken.None` is intentional and must be respected. It may be used for work that must not be cancelled, including required state transitions or framework-owned operations whose completion is necessary for consistency. Do not mechanically replace `CancellationToken.None` with a caller token. Evaluate the operation's cancellation semantics first, and preserve `CancellationToken.None` where non-cancellability is deliberate.

After cancellation has been accepted, terminal-state persistence may need a separate cleanup token so an already-cancelled request or job token does not prevent recording `Cancelled`, `Paused`, or another durable state. Use `CancellationToken.None` when that persistence must complete and the operation is known to be short and bounded by its underlying infrastructure. For potentially blocking or externally dependent cleanup, prefer a separate short timeout token. Such cleanup must:
- be contained at the framework boundary so cleanup exceptions cannot escape;
- log cleanup timeout/cancellation as a warning;
- log other cleanup failures as errors;
- avoid an unbounded token only when the operation could block indefinitely.

## Code File and Folder Creation Rule

New backend code files use the owning project's root namespace, never a folder-derived namespace. For each new folder in production or tests, register `NamespaceFoldersToSkip` with `True` in the owning `.csproj.DotSettings`. Copy the neighboring entries' casing and `_005C` separator encoding.

## Run and Test Commands

Apply root `AGENTS.md` **Verification scope** first. Reading tests and updating callers or fixtures is implementation. Runner discovery and the checks below are for requested validation, not prerequisites for review. Do not build solely to discover errors; build only as needed by the requested operation.

### .NET test runner MCP

Use the mounted .NET test runner MCP (`dotnet_test_runner_mcp`) for discovery and execution. Set `workingDirectory` to the active worktree root. Do not use an IDE run configuration, launch Electron, or start unrelated services to verify a backend change.

- Use `list_test_projects` when the project is unknown, then `find_tests` in the owning project. Use the returned executable selectors, not guessed names or truncated output.
- Run the smallest relevant selection with `run_single_test`, `run_all_tests_in_class` or `run_tests`. Include affected callers and distinct variants. Serialize runs; use `get_failure_details` for retained failures rather than rerunning just to see the output.
- Use an approved native test command only if the MCP is unavailable or cannot preserve the required selection and runner behavior. State the limitation. A failing test is not a runner outage; a timeout is not a pass.

## Verification Gates

Choose by the requested evidence, not as a sequence:

- **Behavior:** select affected operations and callers through **.NET test runner MCP**. Use actual validators, production-shaped fixtures and the owning harness. Include hosted scenarios only for boundaries the requested checks must exercise. Do not weaken assertions to force green.
- **Diagnostics:** use scoped language-server or Rider diagnostics. Include promoted warnings; exclude disabled rules and suggestions unless requested. Keep unrelated failures separate.
- **InspectCode:** only for a requested inspection. Scope JetBrains InspectCode to the relevant solution-relative paths (`--include='<path>'`, `--severity=WARNING`), retaining SARIF under `/tmp`. No whole-solution sweep for a local change.
- Report actual coverage and gaps. Passing tests do not clear diagnostics, and a build or inspection does not establish behavior.

