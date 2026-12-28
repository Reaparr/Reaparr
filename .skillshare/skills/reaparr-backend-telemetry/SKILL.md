---
name: reaparr-backend-telemetry
description: Use for Reaparr backend telemetry instrumentation, ITelemetry contracts, PostHog analytics or person properties, error capture, trace and job correlation, Serilog export, telemetry noise reduction, and delivery verification. Not for frontend-only SDK or replay implementation.
---

# Reaparr Backend Telemetry

Load `reaparr-backend` first. Load the relevant backend unit/integration-test skill when changing tests. This skill owns telemetry-specific decisions; the backend skill owns general coding and tooling conventions.

## Working sequence

1. Read the affected `ITelemetry` contract, matching `Telemetry` partial, business caller, and regression tests. Trace the actual result type and persistence/job boundary before choosing an event or outcome. Current source takes precedence over this architectural guide; do not restore an old signature from examples here.
2. State the fact being recorded, its owner, counting unit, emission point, and suppression cases. Separate intent, accepted work, persisted outcome, and execution attempts. Reuse an existing event when its contract fits.
3. Keep the caller minimal: pass its existing DTO/entity/result into the facade. Implement explicit property projection and outcome classification inside `Telemetry`; migrate every affected caller/test in a clean cutover.
4. Design coverage at the native SDK seam and the relevant business boundary. Distinguish isolated tests, hosted execution, actual ingestion, and packaged/deployed evidence.

Completion means every changed emission has a defined meaning and owner, consumers are migrated, credential exclusions and correlation are preserved, and the report names exactly which verification ran. A local passing test is not ingestion or deployment proof.

## Architecture and source map

All paths below are repository-relative. Read the branch relevant to the task, not every file.

| Responsibility | Owning source |
| --- | --- |
| Business-facing contracts | `src/Application.Contracts/_Shared/Interfaces/ITelemetry*.cs` |
| Central identity, enrichment, admission, settings publication | `src/Application/Telemetry/Telemetry.cs` |
| Feature projections and outcome rules | `src/Application/Telemetry/Telemetry.Accounts.cs`, `Telemetry.Libraries.cs`, `Telemetry.Downloads.cs`, `Telemetry.Integrations.cs`, `Telemetry.Actions.cs` |
| Event/category enums and property/protocol constants | `src/Domain/Telemetry/` |
| Native SDK registration and automatic tracing/export | `src/AppHost/Startup/Startup.Telemetry.cs` |
| Request correlation and unexpected request failures | `src/AppHost/Middleware/TelemetryContextMiddleware.cs` |
| Identity-ready initialization | `src/AppHost/Boot.cs` |
| Quartz context serialization/restoration | `src/Application/_Shared/Extensions/Quartz.JobDataMap.Extensions.cs`, `Quartz.JobExecutionContext.Extensions.cs` |
| Serilog masking and native log export | `src/Logging/LogConfig.cs` |
| Facade projection/capture regression examples | `tests/UnitTests/Application.UnitTests/Telemetry/Telemetry.UnitTests.cs` |

There are three complementary paths:

- Intentional backend business facts go through `ITelemetry` into native PostHog analytics, person-property updates, or exception capture.
- Intentional operation spans start through `ITelemetry` using native .NET `Activity`. ASP.NET Core and HttpClient tracing remain automatic OpenTelemetry integrations.
- Normal `ILogger` calls stay Serilog calls; the native OpenTelemetry sink exports them to PostHog Logs. Do not route every log through the business facade.

PostHog's SDK/exporters own buffering, transport, batching, and delivery behavior. Keep the facade thin: no custom analytics framework, transport, queue, retries, identity system, or generic endpoint event registry. Feature flags, experiments, and surveys are outside this telemetry design.

## Small contracts, explicit payloads

Business callers inject `ITelemetry`, not build information, identity services, or native SDK clients solely to enrich telemetry. The facade owns shared enrichment.

- Pass existing objects rather than unpacking their fields into long signatures. For example, external download submission takes the existing integration identity, `TorrentMetadataTelemetryDTO`, creation and association results, and stage. Keep the hash and Plex part identifier in the business operation, not the telemetry DTO.
- Pass the actual `Result<T>` when the payload determines outcome. Keep `ResultBase` when only result/error information matters. Avoid runtime generic-result casts and avoid manufacturing result copies solely for telemetry.
- A typed token-auth overload already identifies token authentication; callers need not repeat a method enum.
- Shared contracts must respect project dependencies. The existing `ValidatePlexTokenCommandResult` lives in `Application.Contracts`; referencing a DTO from a dependent project would create a cycle. Reuse shared contracts rather than inventing telemetry DTO hierarchies.
- Use enums for event names and finite states/actions/stages. Use `TelemetryProperty`, `TelemetryProfileProperty`, and `TelemetryProtocol` constants for wire keys. Convert enum values to strings at projection/export boundaries, not at callers.
- Passing an entity does not authorize whole-entity serialization. Select outgoing fields explicitly. Existing typed Sonarr/Radarr projections are preferable to adding a common abstraction merely to share assignments.
- Explicit business events and download activity tags retain local IDs, finite categories, outcomes and exact measurements. Omit titles, filenames, paths, names, aliases, network addresses, URLs, machine identifiers, external resource and catalog IDs, hashes and individual preview rows. Keep one task GUID for single-task correlation; report counts for bulk selections, distinguishing requested tasks, resolved tasks, roots and newly created nodes.
- Trust validated internal inputs. Do not add whitespace, range, null, or identity validation around simple telemetry calls. Semantic branches such as cancellation, no-op, partial completion, and credential exclusion are not input validation.
- Keep containment at existing SDK/framework/settings-observer boundaries. Telemetry failure must not change a business result; do not spread try/catch or `Result.Try` around every projection/call.

## Counting and outcome semantics

The event-specific contract wins over a generic success/failure helper. A successful result envelope may contain an unhealthy or incomplete outcome.

| Case | Required interpretation |
| --- | --- |
| Integration connection probe returns `Result.Ok` | Inspect `TestConnectionStatus`: `Success` -> `Succeeded`; `InvalidApiKey`/`UrlIsInvalid` -> `Rejected`; other unhealthy statuses -> `Failed`. Do not copy raw upstream error text into analytics. |
| Plex token authentication succeeds at the wrapper level | Inspect `IsValidated`; false is `Rejected`, not successful authentication. Preserve cancellation and typed authentication-error semantics. |
| Access refresh returns reports with failures/offline servers | Preserve partial work as `Partial`; distinguish no accounts/no work from disabled or missing entities. Use the typed report/response rather than caller-computed outcomes. |
| Plex server connection checks complete | Keep execution outcome separate from `TelemetryHealth`. Completed probes can correctly report `Succeeded` plus `Unhealthy`; do not conflate this contract with integration connection-test outcomes. |
| Integration deletion removes local state but remote cleanup fails | Preserve both facts: overall `Partial`, local removal, remote-cleanup outcome, and forced-deletion flag. |

Low-noise boundaries:

- `LibraryAccessChanged` counts grants and revocations after persistence. Include the refresh-run ID, not individual access rows. Suppress empty and Updated-only reports in the facade; business reports/history remain unchanged.
- Library sync keeps queue admission and persisted terminal outcomes. Comparison keeps terminal outcomes. Separate `LibrarySyncStarted` and `LibraryComparisonStarted` analytics were removed; native job spans retain execution timing. Do not recreate start events just to time work.
- Aggregate server connection checks suppress constituent analytics and emit one aggregate result when enabled. Standalone checks retain their own event. Preserve existing periodic-check suppression.
- Keep logical download lifecycle facts distinct from per-file/attempt spans. Do not turn progress ticks, retries, or every child file into duplicate product-usage counts.
- General media and photo searches report `has_query`, never search terms, lengths, raw filters or filter IDs. Keep validated ordering and pagination. In `MediaQueryFinished`, term detection gates analytics, not error capture: ordinary browsing should not count as a search, but an unexpected browse failure must still be reported. Torznab reports mode, query type, numeric categories and result counts, not search text, season or episode.
- Log a consumed/handled failure at its owning boundary. In particular, do not reintroduce the redundant DASH final-result log alongside existing terminal-failure logging.

Before reducing coverage further, name the question that remains answerable and the information lost. Measure deployed event/log/span volume before proposing sampling changes; low-noise analytics does not imply low total trace/log volume.

## Identity, configuration, and privacy

**Diagnostic usefulness is a requirement of every privacy change**, including exception reporting, HTTP tracing and operational logs. Remove sensitive values while retaining as much safe evidence as possible. A maintainer or AI agent should be able to identify what failed, locate the relevant code in the affected release and follow the operation across errors, traces and logs. Preserve native PostHog stack rendering and source-map resolution. When free text or raw values are unsafe, prefer typed error codes, route templates, timings and readable log templates with safe structured fields. State any remaining diagnostic loss explicitly; never restore sensitive data to close a gap.

- Preserve the existing UUID returned by `IUserService.GetTelemetryId`. `Boot` initializes telemetry after the application account is ready; the facade caches the ID rather than querying per event. Do not substitute a Plex account ID, runtime ID, or new anonymous identity.
- Ingestion host/token are immutable build configuration. Preserve `HasValidTelemetry` eligibility and non-transmitting unconfigured builds across analytics, logs, and traces. Do not introduce runtime ingestion overrides.
- Telemetry admission is owned by `ITelemetry`: if build credentials are missing or `REAPARR_DISABLE_TELEMETRY=true` or `1` is set, telemetry is always disabled; otherwise it follows `IUserSettings.GeneralSettings.ShareUsageAndErrorReports`. Logging (`SignalRLogConfig`), tracing (`RoutineRequestProcessor`), browser bootstrap, and `TelemetryProxy` defer to `ITelemetry.IsEnabled`. Keep local diagnostics independent.
- Only a successful first boot with a newly created account reports `InstallationCompleted`, never a credential reset.
- Use `ITelemetry.IsEnabled` for active collection and browser forwarding, not the presence of a cached UUID. `IsDisabledByEnvironment` exposes the environment override. The settings endpoint delegates preference updates to `ITelemetry.SetTelemetryEnabledAsync(enabled)`, which preserves the saved value when locked by the environment and captures/flushes `TelemetryDisabled` or `TelemetryEnabled` with `$set.telemetry_enabled` on the same installation UUID when changed. Never persist transition markers or replay missed events.
- Current configuration belongs in native person properties; history and effective operation context belong on events/spans. Initialization publishes the current settings snapshot; the existing `SettingsUpdated` signal refreshes properties and emits `SettingsChanged`.
- Use existing DTOs/mutation owners. Snapshot values preserve non-sensitive configuration and explicit false/zero/null values, but omit server names, machine identifiers, reverse proxy URLs, base paths, IP/CIDR allowlists, host environment paths, and Seq URLs—substituting boolean presence or counts where feature usage is useful.
- Do not add a per-setting enum/default registry or a second settings comparison model. The existing publication path is signal-driven, not proof of a field-level diff or no-op suppression. Changing those semantics requires an explicit task.
- Inspect DTO projection and mutable-state timing when adding settings fields; publish committed state, not a reused mutable 'before' object. Credentials must be deliberately excluded from new analytics, profile, exception-context, and replay payloads.
- Keep additional operational masking on the PostHog Serilog branch only. Mask known structured fields for titles, filenames, paths, queries, server/library names, aliases and integration names/URLs, including nested requests. Strip raw `LogEvent.Exception` payloads before OTLP export (preserving `ExceptionType`, `ExceptionHResult`, and `InnerExceptionType`) and scrub embedded filesystem paths from pre-formatted message templates. Tag move/download progress ticks with `DownloadProgress = true` so they stay local. Retain readable templates, local IDs, task GUIDs, measurements, caller locations and correlation. Local files, console, SignalR and Seq keep their existing masking policy.
- `UNMASKED=true` bypasses both Serilog masking layers, not the PostHog exclusions for download progress and Plex account free text or the removal of redundant attributes. Check exclusions before remote masking. Selective masking cannot protect arbitrary text, exception messages or unknown property names. Use named fields instead of interpolation and cover new private fields at the native log export boundary. Native PostHog exception filtering remains separate.
- Browser capture and replay have separate masking boundaries. Preserve backend session correlation; do not implement browser work incidentally.

## Correlation and native error ownership

`BeginRequest` attaches the cached identity and optional browser session header to native activity/log context. Central capture adds current W3C trace/span IDs, session context, build/runtime metadata, and native profile-processing properties.

Quartz helpers carry traceparent, tracestate, and session context in existing job metadata. `BeginJob` starts a consumer activity from that parent and enriches log context with job key/fire-instance identity. Unparented jobs must not inherit the scheduler's unrelated ambient activity; disposable scopes restore context. Retain existing task IDs, library IDs, refresh-run IDs, and operation identities rather than introducing a second correlation system.

Unexpected exceptions use native SDK exception capture through the facade. Expected rejection/cancellation is an outcome, not automatically an error-tracking exception. Request middleware preserves the original exception and excludes ordinary request-abort cancellation. Automatic HTTP instrumentation does not separately record exceptions where explicit error ownership is configured; preserve the ingestion-host exclusion to avoid tracing telemetry's own outbound traffic.

Keep `Telemetry.SanitizeExceptionEvent` registered as the SDK's `BeforeSend` hook. The facade selects application properties; remove sensitive SDK fields from outbound `$exception` events in place rather than rebuilding the native schema. Preserve types and causes, ordered application and dependency frames (`in_app` distinguishes Reaparr), source basenames and positions, operation, HTTP status and correlation. Prefer typed failure details such as HRESULT, network error categories and JSON offsets over free text. Use matched route templates only, never the raw request path. Exclude messages, free-form stacks, absolute paths, source excerpts and arbitrary data throughout the chain, including account failures. Review new fields on SDK upgrades and check the serialized native batch when changing the SDK or filter.

Before diagnosing a missing span, check `Startup.Telemetry.cs`. The proxy path and outbound ingestion/asset destinations are excluded. `RoutineRequestProcessor` uses raw URLs only to classify selected fast, successful GET/HEAD spans (scheduled identity probes, polling, health and static assets) before export. Do not suppress slow or failed operations. Name HTTP spans by normalized method and matched server route template, never a raw path or destination. Preserve timings, status, error types, protocol and trace relationships. Exclude URLs, addresses, ports, raw headers (including inherited `tracestate`), free-form status descriptions and exception text. `HttpClient` can add native exception events even with `RecordException` disabled; retain their type and timestamp only.

`AllJobListener` captures unexpected escaped failures, excluding already reported job failures and requested cancellation. Keep this separate from the feature's own handled-result capture and lifecycle publication. Check request scope disposal in `tests/UnitTests/AppHost.UnitTests/Middleware/TelemetryContextMiddleware.UnitTests.cs` and job propagation in `tests/UnitTests/Application.UnitTests/BackgroundServices/Quartz/QuartzTelemetryMetadata.UnitTests.cs`.

### Result exceptions

- Preserve the original exception, its stack and its first capture site through `Result.Try`, direct `ExceptionalError`, `CausedBy`, custom handlers and result conversions. Keep caller file **name**, member and line in diagnostic context, not public error metadata. Respect the existing account privacy boundary.
- `Telemetry.CaptureErrors` owns traversal. Check every branch of nested and merged results, not just the first match. Capture each distinct unexpected exception instance once per `CaptureErrors` call, even when several errors share it. Preserve cancellation suppression and ordinary rejection semantics. Operational warning logs and exception capture are separate decisions.
- For a shared change, cover the applicable sync, `Task` and `ValueTask` overloads, payload and non-payload results, forwarding and shared causes. Check the native serialized exception and caller properties, not just the presence of an event. See `tests/UnitTests/Application.UnitTests/Telemetry/TelemetryNativeCapture.UnitTests.cs`.

## Verification and investigation

For a reported incident, correlate the deployed version, time window, operation and trace with nearby logs before blaming the frame named by PostHog. Check whether the current source already fixes it. Distinguish an actionable defect from an expected rejection, recovered attempt or historical occurrence. Do not declare a production fix from a local test or an old event count.

For coverage claims, first check which release channels actually shipped the change. Measure browser-session propagation on browser-originated work, not all scheduled jobs. Follow one real interaction through its matching event, trace and logs; unrelated samples with similar timestamps do not prove correlation.

For requested validation, select evidence within root `AGENTS.md` **Verification scope**:

- Facade tests capture native SDK arguments: exact event, outcome, selected values, identity/context, credential absence, and zero emissions on suppressed paths. Include successful envelopes carrying unhealthy/incomplete payloads.
- Feature tests verify result/state transitions and emission timing, not just mock forwarding. Assert no duplicate constituent events, no completion before persistence, and preserved business results when SDK admission fails.
- Hosted tests exercise request/job/context boundaries when those change. Use the repository test runner and test skills; do not weaken assertions or change telemetry eligibility to force green.
- Native SDK acceptance is not remote receipt. Actual ingestion evidence must establish the expected event/profile/error/log/trace and correlation in PostHog. Use current official SDK/product docs for API changes and verify the installed SDK version; documentation for a newer version is not compatibility proof.
- Packaged Docker/desktop and deployed verification are separate gates. Keep them open until the authorized merge/deployment occurs; do not merge, deploy, or mutate remote services to close a local coding task.

Do not encode old test counts, one-session CodeScene skips, or manually verified diagnostic delivery as permanent proof. Preserve prior evidence without presenting it as verification of later edits. For an unconfigured diagnostic response, inspect build eligibility and readiness rather than adding fallback credentials or bypasses.

Official SDK reference: https://posthog.com/docs/libraries/dotnet
