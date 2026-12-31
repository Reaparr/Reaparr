---
name: reaparr-frontend
description: Use for Reaparr frontend work in src/AppHost/ClientApp or browser journeys in tests/EndToEndTests, including Vue, Nuxt, TypeScript, Pinia, RxJS, Quasar, PrimeVue, Playwright C#, Vitest, configuration, reviews, debugging and refactors. Load before narrower frontend skills.
---

# Reaparr Frontend

Load this first for work in `src/AppHost/ClientApp/` (paths below are relative to it), including reviews and tests. Follow root `AGENTS.md` for Bun, API generation, service startup and instruction maintenance. For backend work also load `reaparr-backend` before inspecting that layer.

## Secondary Skill Routing

Load this skill first, then load narrower skills when the task matches.

| Task | Load next |
| --- | --- |
| Vue SFCs, components, pages, composables, styling, UI behavior | `reaparr-frontend-components` |
| Regenerating the TypeScript API client or changing its OpenAPI source | Root `AGENTS.md` **API generation** and `reaparr-backend` **Internal OpenAPI and TypeScript client** |
| Pinia stores, store setup, state, actions, getters, consuming generated endpoints, SignalR subscriptions, RxJS observable flows | `reaparr-pinia-store` |
| Frontend Vitest unit tests under `src/AppHost/ClientApp/tests/` | `reaparr-frontend-unit-tests` |
| Playwright C# journeys, browser fixtures, focused runs and CI | `reaparr-frontend-integration-tests` |
| Regression, diff or simplicity review | `reaparr-code-review` |
| Download snapshot, live patches, task actions and transfer | `reaparr-download-lifecycle` |
| Comparison badges/details or overview snapshot behavior | `reaparr-media-comparison` or `media-overview-cache` |
| Sonarr/Radarr configuration and progress | Matching `reaparr-sonarr-integration` or `reaparr-radarr-integration` |

Use available generic framework skills only for gaps, not to replace project conventions.

## Before writing or reviewing code

1. Trace the actual user action from `src/pages` or `src/components` through `src/store` to the request, generated DTO (`@dto`) or live event and back to the rendered state. Check existing actions and `src/types/api` before adding a request. Confirm the wire payload before blaming reactivity.
2. Render existing facts directly. Prefer a stable field on the initial resource to a second lookup, parallel ID map or larger progress message. Keep one owner for aggregation, eligibility and telemetry. Browser intent and backend outcome are different facts. Do not reconstruct a backend outcome from a click.
3. Keep local interaction state local. Shared domain state, requests, invalidation and event reconciliation belong in the owning Pinia store, not new event buses or a page-level duplicate. Extract a composable for reusable behavior, not a forwarding call. Avoid identity-only computed wrappers and broad watchers that refetch on unrelated changes.
4. For asynchronous work distinguish submission, acceptance, terminal outcome and refresh. Check duplicate clicks, slow requests, errors and newer events overtaking old responses where reachable. Keep independent screens usable; a failed request must not leave controls permanently busy or report completion.

## Runtime boundaries

- `nuxt.config.ts` configures the client-only app, aliases, CSS, locales and imports. Check `src/AppHost/ClientApp/app.vue`, `src/layouts` and `src/plugins/1.quasar-defaults.client.ts` before overriding shared UI behavior. `src/plugins/3.boot.client.ts` wires Axios, session handling and startup. Use its backend-only 401 handling; do not treat a cancelled request as a lost session.
- `src/store/globalStore.ts` authenticates before dependency setup. SignalR connects before the download and background-job snapshots are subscribed; these loads reconcile live events without gating page readiness. Do not put independent slow reads back into the blocking startup join. Check reset, reconnect and a second sign-in for stale data or duplicate listeners.
- Keep localized copy in all configured `src/lang` catalogs. Use static keys and preserve interpolation arguments. The pre-Vue loading template reads its own messages from the catalogs; test that boundary separately when it changes.

## Core Frontend Patterns

- Use Vue Composition API and `<script setup lang="ts">`. Follow Nuxt's registered auto-imports in SFCs; import Reaparr stores explicitly from `@store`, never `#imports`, even when older code differs. Use VueUse `get`/`set` for refs in scripts; templates unwrap refs.
- Keep existing RxJS flows observable. Component subscriptions use `useSubscription` from `@vueuse/rxjs`; store and plugin lifetimes are different. Follow `reaparr-pinia-store` for setup, reset and teardown rather than copying component cleanup.
- Use `consola` for application logging; ESLint enforces the console restriction in client sources. Preserve actionable failure context without credentials.
- `src/plugins/2.posthog.client.ts` initializes `posthog-js` only after a successful public bootstrap returns the installation UUID. Do not enable the auto-initializing Nuxt module: stored consent must not cause SDK traffic before admission. Drop early events, keep Web Vitals enabled at admitted initialization, and enable or disable capture directly when `settingsStore.isTelemetryEnabled` changes without duplicating pageviews or recordings. Route SDK traffic through Reaparr’s gated `/e` proxy. Restrict event and person properties after SDK enrichment. Use registered route templates for page context and heatmap keys, never real URLs, hosts, titles or referrers. Keep structural autocapture, not DOM content or dynamic selectors. Preserve native identity, session and performance fields. Session recording has separate masking hooks; leave its snapshot payload opaque.
- Suppress known browser noise before filtering native `$exception` events. Browser properties can contain arbitrary caller data, so select safe diagnostics even inside native frames and mechanisms. Preserve types, cause links, same-origin application frame basenames, methods, positions, operation, status and correlation. Keep native `web:javascript` frames with a function (`?` when unknown) and validated `chunk_id` and `$release_id` UUIDs for private source maps. Use only fixed diagnostic descriptions, never raw messages, stack strings, source excerpts, request/response objects or arbitrary context.

### Utility Functions

Prefer VueUse for browser/reactive concerns (listeners, timers, visibility, breakpoints, storage) and existing `lodash-es` utilities for transformations (cloning, grouping, ordering, deduplication). Prefer straightforward native code when simpler. Do not add a helper layer to wrap a standard operation.

## Verification Gates

Apply **Verification scope** in root `AGENTS.md` first. Do not start checks for a review handoff. For requested validation, choose by the evidence needed, not as a sequence:

- **Static:** use scoped diagnostics, focused ESLint or `bun run typecheck` as appropriate. The ESLint config owns SFC block/declaration order, casing, translation keys and reactivity checks. Do not reorder executable statements across initialization dependencies to please a sorter.
- **Behavior:** select affected Vitest files and callers through `reaparr-frontend-unit-tests`; for Playwright use `reaparr-frontend-integration-tests`. Mocked API success does not prove backend persistence. No package build for error discovery or runtime checks for skill-only edits.

## Browser Verification

For requested browser verification, exercise the affected behavior on the actual surface. Use `agent-browser-chromium` with remote Chromium for unattended checks and the supervised browser route for authentication or an existing session. Follow root startup instructions for local runs; use the designated target for smoke tests. A focused browser check does not require a separate Playwright run.

Use the real control and check the visible result, relevant requests, console and persistence after refresh where applicable. For responsive changes check narrow and desktop widths, long labels, accessible actions and interaction cost, not just a wide screenshot. If visual styles disappear verify Quasar CSS loads before adding local overrides. Report the smallest useful evidence or the exact launch/authentication gap; never imply a browser pass from a unit test.
