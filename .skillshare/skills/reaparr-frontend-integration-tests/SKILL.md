---
name: reaparr-frontend-integration-tests
description: Use for Reaparr Playwright C# journeys in tests/EndToEndTests, BrowserOnly and FullStack fixtures, SignalR ordering, focused TUnit browser runs and Playwright CI failures.
---

# Reaparr Frontend Integration Tests

Load `reaparr-frontend` first. For C# fixtures also load `reaparr-backend`; for hosted Reaparr behavior use `reaparr-backend-integration-tests`.

Choose the category by what must fail when the product regresses:

- **BrowserOnly:** use `BrowserApp` to serve the generated SPA, controlled HTTP responses and real SignalR hubs. This proves browser requests and rendering under controlled conditions, not backend persistence.
- **FullStack:** use `BaseContainer` with `BrowserClientRoot`, `BrowserListenAddress` and real authentication as in `FullStack/AuthenticationTests.cs`. Keep Reaparr routes, SQLite, jobs and transfers real. Control only external services and assert the resulting durable state.

## Core test model

Playwright tests are complete user workflows. Prefer a small number of meaningful journeys over a large matrix of tests that repeat the same setup and assert one implementation state each.

A good workflow proves:

1. The user starts from a deterministic page state.
2. The user performs the real UI action.
3. The browser sends the expected request.
4. The response matches the API contract.
5. The UI renders the intermediate and final outcome.
6. A refresh or subsequent read observes the changed state.

Keep the user actions visible in the test. Small assertion or fixture helpers are acceptable when they do not hide the workflow; do not hide an entire journey behind a shared helper.

## Workflow sizing

- Keep fewer total workflows than individual state cases.
- Combine related states in one ordered workflow when they belong to the same user journey.
- Do not create one test per enum value, progress stage, or identical error branch.
- Put failure and recovery variants into the complete workflow when they are part of the feature contract.
- Split files when independent domains or products have genuinely different journeys; do not duplicate a generic state matrix merely to increase test count.
- Share `BrowserSession` with `[ClassDataSource<BrowserSession>(Shared = SharedType.PerTestSession)]`. Each journey gets a fresh context and host. Keep fixture state local to the test.

## Arrange deterministic state

1. In BrowserOnly, construct `BrowserApp` with the required accounts, servers, libraries and settings. Register scenario routes before `app.RunAsync(Browser, async page => ...)`.
2. Override only the methods and paths the scenario needs. Unexpected API traffic fails the journey.
3. Use C# DTOs and direct property access for fixture state and request assertions. Use a typed test model for synthetic fields and retain raw JSON for exact payload or privacy checks. `BrowserApp` wraps ordinary responses; use an `IResult` for an explicit HTTP status or raw response.
4. Check meaningful query parameters and request fields. `GetByTestId` targets `data-cy`.
5. Make successful writes change what the next list or detail request returns.
6. Assert the initial state before changing it when that state is part of the workflow, such as an unconfigured item, an empty list, or disabled actions.

A static GET response that always returns the original fixture is insufficient for a persistence workflow: it can let a test pass even when the application never updates or refreshes its state.

## UI-first workflow rules

- Trigger create, edit, test-connection, save, setup, and close actions through the UI.
- Do not call stores directly or mutate application state to advance a workflow.
- Prefer stable `data-cy` selectors and user-visible text where appropriate.
- Test validation on the actual controls: make the input invalid through the UI, blur or select as a user would, assert the field message, and assert the relevant action remains disabled.
- Before a valid save, prove that no persistence request was sent; after the valid action, assert exactly one expected request.
- Assert request method, important request fields, response status/data, and the resulting visible UI state.
- For a connection check, assert the request and visible result before continuing to save.
- For a mutation, assert the refreshed list/card/detail state rather than stopping at the network response.

A `data-cy` target may wrap the interactive element. Locate the native input or button within the control and assert observable validation state.

## SignalR and backend progress

In BrowserOnly, use `BrowserApp.SendAsync` on the subscribed hub and `DisconnectAsync` for transport loss. The real client negotiates MessagePack for downloads and JSON for the other hubs. In FullStack, trigger the real publisher. Do not inject store state or invoke client callbacks.

The workflow must start the real UI action that subscribes to the backend progress first. Then:

1. Publish a typed backend progress payload.
2. Wait through a retryable visible assertion for the expected UI state.
3. Assert the relevant status and user-visible text.
4. Continue with the next backend event.

Do not use arbitrary sleeps as a SignalR synchronization mechanism. A visible state assertion is the synchronization point.

### Ordered progress workflows

Keep progress coverage in one ordered flow when the stages form one user journey:

- Exercise meaningful failure/recovery transitions in sequence instead of creating one test per stage.
- For a recoverable stage, publish failure, assert its error status/text, assert earlier stages remain successful and later stages remain pending, then publish success and assert recovery.
- Treat terminal completion as the terminal success milestone unless the product contract explicitly supports terminal failure/retry.
- Assert intermediate status and meaningful visible text, then assert the final request and final page/card state.
- Foreign-event or unknown-stage filtering is separate regression coverage, not a default reason to multiply the main workflow. Add it only when explicitly required by the feature or bug.

## Async and synchronization

Arm `RunAndWaitForResponseAsync` around the triggering action. Match method, route and significant query fields, then use retrying `Expect` assertions on the visible result. For a held response, signal arrival with a `TaskCompletionSource`, await release with bounded cancellation and release it in `finally`. Never use a fixed sleep to order events.

## Selecting a check

Follow **Verification scope** in root `AGENTS.md`. For an authorized check:

1. Reuse `.output/public` if the client and build environment match. Otherwise generate the same-origin Docker client in ClientApp as described in `AGENTS.md`. The isolated key enables native telemetry tests. Keep captures on the test host and block direct analytics traffic.
2. Use the approved remote Chromium endpoint in `PLAYWRIGHT_CDP_ENDPOINT` and the authorized private interface in `REAPARR_E2E_LISTEN_ADDRESS`. Keep the endpoint secret. Kestrel assigns a fresh port. CI installs Chromium matching the Playwright package.
3. Select the affected TUnit journey in `tests/EndToEndTests/EndToEndTests.csproj`, for example `--treenode-filter '/*/*/AuthenticationTests/ShouldRetainLoginAcrossReloadAndRevokeAccessOnLogout'`. Use a category or the whole project only for that requested scope. CI runs FullStack separately from three complementary browser class partitions. Keep new journeys categorized.

## Failure diagnosis

Match the failing TUnit case to its `trace.zip` and `failure.png` in the test output's `TestResults` directory. CI uploads these with TRX in `playwright-results-<shard>`. Inspect the first page error, unexpected request or stale response before downstream timeouts. For connection failures check the assigned address and browser reachability. Preserve unexpected application failures and avoid broad exception suppression.

## Completion criteria

For checks within the authorized scope, confirm the following and report what was not exercised:

- the affected scenario passes in isolation;
- the workflow count remains focused rather than one-test-per-state;
- validation, request/response, refresh, and final visible state are asserted where relevant;
- SignalR updates reach the real client over the subscribed transport;
- no arbitrary sleeps or broad exception suppression were added;
- consolidated journeys retain the original failure paths and parameterized cases.
