---
name: reaparr-frontend-unit-tests
description: Use when creating or updating Vitest unit tests for the Reaparr frontend (Nuxt/Vue/Pinia/RxJS stores), especially for store setup, actions, getters, and RxJS observable flows that must follow the project's boilerplate, path alias, mock data, and naming conventions.
---

# Reaparr Frontend Unit Tests

## Overview

Load `reaparr-frontend` first and the relevant store or component skill. Use this skill for Vitest discovery, test design and execution.

**Working directory:** The frontend lives at `src/AppHost/ClientApp/` from the repo root. All paths in this skill are relative to that directory (e.g. `tests/nuxt/` means `src/AppHost/ClientApp/tests/nuxt/`).

`vitest.config.ts` defines the `nuxt` project under `tests/nuxt/`, with `tests/_base/global-auth-setup.ts` and `tests/setup-router-mock.ts` as setup files. Match the nearest maintained test: `stores/` for actions and setup, `components/` for rendered behavior and `conversion/` for transformations. Do not bootstrap HTTP or the whole app for a pure conversion.

## When to Use

Use this skill when:
- Writing or modifying TypeScript tests under `tests/nuxt/`.
- The subject is a Pinia store action, getter, or setup flow.
- The test involves mocking HTTP endpoints with `axios-mock-adapter`.
- You need to assert on RxJS observable emissions or completion.

Do not use this skill for backend C# tests (`tests/UnitTests/`) or Playwright browser journeys (`tests/EndToEndTests/`).

## File Placement

```
tests/nuxt/stores/<store-name>/<method-or-behavior>.test.ts
```

- One concern per file. `setup.test.ts` tests only the setup flow. Additional behaviors get their own file (e.g., `get-servers.test.ts`, `filter-media.test.ts`).
- Mirror the store name from `src/store/` (e.g., `serverStore` → `server-store/`).

## Test Quality Gate

Do not write tests merely to reach a requested count. A number like "add 20 tests" is a budget or lower bound, not the success criterion. First map the code under test, identify high-risk behavior, and choose tests that would catch meaningful regressions. If the requested count would force low-value tests, stop and report the highest-value test plan instead of padding.

Before adding tests, inspect existing tests for the same store/component and explicitly avoid duplicate coverage. Prefer behavior that crosses boundaries or encodes contracts:
- API request parameter contracts and omitted/default parameters
- RxJS success, failure, cancellation, and finalization paths
- cache invalidation, deduplication, pagination, and query-hash behavior
- interactions with other stores, settings, route query state, and generated API DTOs
- edge cases that previously failed or could plausibly regress

Reject weak tests such as:
- default value assertions that do not protect a behavior contract
- direct setter/getter tests with no observable consequence
- duplicating existing tests with different wording
- assertions that only prove mocks were configured
- broad "kitchen sink" tests added to inflate count

Every new test must earn its place by answering: "What bug would this fail for?" If the answer is unclear, replace it with a stronger test or do not add it.

## Test setup and observable assertions

- For HTTP-backed stores follow `tests/nuxt/stores/global-store/setup.test.ts`: `baseVars()` at describe scope, `baseSetup()` in `beforeAll`, a fresh `getAxiosMock()` and `setActivePinia(createPinia())` in `beforeEach`. Import helpers from `@services-test-base`. Use `// Arrange`, `// Act`, `// Assert`.
- For a conversion that only reads settings, follow `tests/nuxt/conversion/download-actions.conversion.test.ts`: fresh Pinia, seeded DTOs, no network adapter. For components exercise a visible interaction; assert rendered state, not private methods.
- For an observable action use `subscribeSpyTo` from `@services-test-base`. Subscribe once and await completion for a finite action. Do not wait for a live stream to complete; drive its next event explicitly and dispose of it.

```ts
const result = subscribeSpyTo(store.setup());
await result.onComplete();
// Read emissions
result.getFirstValue()    // first emitted value
result.getLastValue()     // last emitted value
result.getValues()        // all emitted values (array)
result.receivedComplete() // true if observable completed
```

Only run `setup()` when the test needs that loaded state or is exercising setup itself. For races, hold one response pending, deliver a later event, then release the response. Check user-visible state and request counts before and after. For setup, distinguish page readiness from completion of independent background snapshots.

## HTTP Mocking

Use `mock` (axios-mock-adapter) assigned from `getAxiosMock()` in `beforeEach`. Wrap response values with `generateResultDTO`.

```ts
// Single reply
mock.onGet(PlexServerPaths.getAllPlexServersEndpoint())
  .reply(200, generateResultDTO(servers));

// One-time reply then a permanent reply (for setup + refresh flows)
mock.onGet(PlexServerPaths.getAllPlexServersEndpoint())
  .replyOnce(200, generateResultDTO([]))
  .onGet(PlexServerPaths.getAllPlexServersEndpoint())
  .reply(200, generateResultDTO(servers));

// Regex URL match
mock.onGet(new RegExp('/api/PlexMedia')).reply(200, generateResultDTO(data));
```

`generateResultDTO(value)` returns `{ value, isSuccess: true, statusCode: 200, errors: [], successes: [] }`.

## Pre-Mocked Endpoints

`tests/_base/global-auth-setup.ts` supplies broad defaults for mounted views. Calling `getAxiosMock()` installs a **new** adapter, not another layer over those replies. Check `tests/_base/base.ts` for the smaller default set (authentication, jobs, server deletions and library sync status). Explicitly mock every other request reached by setup and the action. Keep `onNoMatch: 'throwException'`; don't add a global catch-all to silence unexpected calls.

Use actual response shapes, e.g. a download snapshot includes both `downloads` and `patchSequenceByServer`. For mutations, check the submitted payload and make subsequent reads reflect the changed state. Prove failure leaves the right data and controls usable.

## Mock Data and Factories

Use `@mock` (barrel re-exporting factories, helpers, and interfaces) for all test data:

```ts
import { generateResultDTO, generatePlexServers, generateSettingsModel, Seed } from '@mock';
import { generateJobStatusUpdate } from '@factories';
```

Use a deterministic `config` seed so tests never produce random data:

```ts
config = {
  seed: 263,
  plexServerCount: 3,
  plexMovieLibraryCount: 2,
};
const seed = new Seed(config.seed!);
const plexServers = generatePlexServers({ config });
```

Use `generateResultDTO` for successful responses and `generateFailedResultDTO` for failed results. Check the current exports in `src/mock-data/index.ts`, `src/mock-data/factories/index.ts` and aliases in `nuxt.config.ts`; prefer `@api-urls` for route helpers.

## Naming Rules

- File: `<method-or-behavior>.test.ts` (kebab-case), e.g., `get-servers.test.ts`
- `describe`: `'StoreName.methodName()'` or `'StoreName - Behavior Group'`
- `test`: `'Should <verb phrase> when <condition>'`

## Requested Vitest runs

Apply root `AGENTS.md` **Verification scope** before discovery. From ClientApp, discover affected files with `bun run vitest list --config vitest.config.ts --filesOnly <filter>`. Pass the selected paths to `bun run unit-test`, including affected callers within scope. For example:

```bash
bun run unit-test tests/nuxt/conversion/download-actions.conversion.test.ts
```

Check the selected files and completed results; no matches is not a pass. Reserve the unfiltered script for an explicit suite request.
