# Plan 003: Publish Reaparr runtime settings and build metadata to PostHog profiles

**Status:** Planned · **Baseline:** `9a293d8b0` · **Dependencies:** none

## Goal and scope

At telemetry-eligible startup, publish resolved, typed `IAppRuntimeInfo` settings and `IAppBuildInfo` metadata to the existing PostHog person profile. The profile represents the latest startup snapshot received for that telemetry identity; if processes share an identity, the last received update wins. No separate event, opt-in, raw environment scan, or custom-key inventory.

## Existing seams

- `src/Environment/Interfaces/IAppRuntimeInfo.cs` defines the typed source. `src/Environment/AppRuntimeInfo.cs` resolves settings from the environment and supplies existing defaults.
- `src/Environment/Interfaces/IAppBuildInfo.cs` defines the build metadata source. Startup profile fields are grouped in the `buildtime` object. Existing top-level event metadata keeps its original keys.
- `src/Application/Telemetry/Telemetry.cs:52–68` establishes the identity and calls `PublishSettings(changed: false)`. Its current `PublishSettings` sends a separate event-properties dictionary and person-properties dictionary via `Capture`.
- Keep `LOG_ENV_VARS` and existing event metadata unchanged. This plan does not change the settings update signal or process identity.
- [PostHog’s .NET SDK](https://posthog.com/docs/libraries/dotnet#person-profiles-and-properties) supports `Capture` with `personPropertiesToSet` for overwritable profile properties. Reuse the existing `$set` capture rather than sending a separate event or using a management API. Profile properties travel inside the `$set` payload, not as top-level analytics properties.

## Implementation

1. **Define an explicit profile projection.** Store runtime fields in a `runtime` object whose keys are exact `EnvKeys` values, including case. In HogQL, use `person.properties.runtime.REAPARR_DOWNLOADS_PATH`. Read from the injected `IAppRuntimeInfo`; do not serialize the interface or enumerate its properties dynamically.
   - **Resolved values:** `PUID`, `PGID`, `AppPort`, `LogLevel` (enum name), `DotnetEnvironment` (exact typed value, including empty), `ShouldLogEnvVars`, `IsIntegrationTestMode`, `IsDesktopEmbeddedDisabled`, `IsUnmasked`, and `IsAuthenticationDisabled`. Preserve defaults and explicit false. Do not publish separate Development or Production flags because neither has its own environment key. Operators must not put secrets in the .NET environment name.
   - **Exact resolved path values:** `DataPath`, `ConfigPath`, `DownloadsPath`, `MoviesPath`, `TvShowsPath`, `MusicPath`, `PhotosPath`, `OtherPath`, `GamesPath`, and `AppImage`. Publish the accessor strings, not presence flags, and write an empty string when unset so the previous path is cleared. Do not synthesize paths from other settings or file-system defaults.
   - **Other resolved values:** publish the effective `HeaderAuthTokenName`, including its default `X-Auth-User`; never read or send an incoming header value. For `SEQ_Url`, publish the parsed HTTP(S) origin (scheme, host, port), not a presence flag. Discard user info, path, query, and fragment because they can contain credentials; use an empty string when unset or invalid, never a raw fallback.
   - **Excluded:** `GitHubToken`, `SEQ_ApiKey`, `GetAllEnvironmentVariables`, and `AppRunId`. Do not read these properties for the projection. Review new runtime properties explicitly before export.
2. **Extend the existing startup profile write.** In `Telemetry.PublishSettings`, add the projection only when `changed` is false. Build the existing event-properties copy before adding runtime fields to the person-properties dictionary, so none of the new fields are copied into event properties. Use the same `Capture` call, admission guard, best-effort boundary, and telemetry identity. Do not add a capture, `$set_once` fields, or runtime profile updates on `SettingsChanged`.
3. **Complete the build metadata on the same profile write.** Store `version`, `informational_version`, `build_date` (UTC), `release_channel` (`dev` or `stable`), `runtime_mode`, `runtime_identifier`, and `platform` (OS enum name) in the `buildtime` object. Do not add redundant Docker/desktop or OS booleans or publish the telemetry host, project token, or eligibility flag. Both objects are person properties only and are not republished by `SettingsChanged`. Do not write the old flat keys; previously ingested flat keys are not removed by this change.

## Verification and rollout

- In `tests/UnitTests/Application.UnitTests/Telemetry/Telemetry.UnitTests.cs`, capture native SDK arguments for startup and a subsequent `SettingsUpdated`. Assert exact profile values for paths, the effective header name, a noncanonical .NET environment name, defaults, false flags, and all build fields. Verify Seq URL credentials and discarded components never appear, including on malformed input. Test an unset/default snapshot under the same identity to verify paths and the Seq origin are overwritten with empty strings rather than omitted. Verify no new fields are copied into event properties, no additional capture occurs, and protected getters are not read for the projection. Use synthetic typed values and no process-wide environment mutations. Preserve no-capture behavior for ineligible builds or missing identities.
- After implementation, run scoped diagnostics and the required warning-level InspectCode pass on changed C# files; run the `TelemetryUnitTests` class through the repository’s .NET test runner MCP. Require all selected tests to pass.
- After separately authorized smoke deployment, use PostHog MCP `read-data-schema` with `{"query":{"kind":"entity_properties","entity":"person"}}` to check the new fields. Inspect the smoke identity's profile after startup with synthetic typed settings and again after removing an override. Confirm exact paths, safe Seq origin, an overwritten empty path, build metadata matching the deployed artifact, and no new standalone startup event. SDK admission alone is not proof of ingestion. Do not create remote artifacts before approval.
