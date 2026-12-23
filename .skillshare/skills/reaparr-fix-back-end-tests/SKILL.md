---
name: reaparr-fix-back-end-tests
description: Use when investigating and fixing failing Reaparr backend unit or integration tests, including a single failure, multiple test projects or shared BaseTests infrastructure.
---

# Fix Reaparr Backend Unit and Integration Tests

## Required First Skills

Before using this skill, load and follow:

1. `reaparr-backend`
2. `reaparr-backend-unit-tests` for work under `tests/UnitTests/`
3. `reaparr-backend-integration-tests` for work under `tests/IntegrationTests/`

Use the tooling and verification rules in `reaparr-backend` and the matching test skills. This workflow is for repairing failures, not a requirement to run the solution for each backend change.

## Goal

Identify, fix, and verify all failing backend tests under both `tests/UnitTests/` and `tests/IntegrationTests/`. Fix root causes rather than suppressing failures, weakening assertions, adding retries, or making test behavior non-deterministic.

A named failure, class, project or supplied set of failures defines the scope unless the user asks for a wider sweep. For a whole-backend repair, address unit failures before integration failures. Do not expand a focused fix into unrelated cleanup.

## Primary Test Runner

Follow `reaparr-backend` **.NET test runner MCP**. Do not infer results from IDE session state.

### Run discipline — mandatory

Test execution is for obtaining a failure inventory and validating a specific fix; it is **not** a substitute for diagnosis.

- Reuse current failure output. Group failures by cause, then verify the fixed behavior and affected callers together. Do not repeat the suite between batches.
- Never run test projects concurrently. .NET builds write shared `bin/` and `obj/` outputs in this repository; parallel runs can cause file-lock errors and missing-artifact failures that are infrastructure noise, not product-test failures.
- Run at most one test command at a time. Do not launch another until its result has returned or it has timed out.
- A timeout is not a pass. Recover available failure details, then use runner discovery to partition the required scope into smaller selections. Report any missing coverage.
- Check the runner's outcome, executed selection and explicit failure details; do not invent totals from inconsistent counters.
- Do not edit production or shared-test infrastructure while merely trying to expose more exception text. Read the relevant test, implementation, and registrations first. Diagnostic-only edits must be reverted before any fix is proposed.

For **whole-backend repair only**, use `list_test_projects` and `list_tests_summary` to establish coverage. Use `run_all_tests` for a missing solution-wide failure inventory and for final verification of the entire requested suite. Include both unit and integration projects.

## Workflow

### 1. Capture the Failure Inventory

- Identify which failures are in scope and whether they share a cause. A reported failure is evidence, not a reason to rerun just to confirm it.
- Record every failing test with its project, fully qualified name, assertion/exception, and stack trace in the working notes before editing.
- Group failures by common test fixture, production class, fake-data configuration, shared database utility, or other likely common root cause.
- Do not modify code until the complete failure inventory is understood, unless a single obvious common root cause prevents all useful execution.
- Treat logs as evidence, not assertions. If logs show a transition completed but the assertion reads old state, inspect asynchronous completion and EF tracking before changing production behavior.
- Build failures caused by another simultaneous test/build process (locked `bin/obj` files or missing copied artifacts) are not a test failure inventory. Wait for competing work to stop and then run only the required focused scope.

### 2. Diagnose Using Rider MCP

For each failure group:

- Use Rider MCP to locate the failing test, its test base class, the system under test, and relevant fake-data or database helpers.
- Read the full test method and enough neighboring implementation to understand setup, act, and assertions.
- Trace data creation and persistence boundaries. In particular, verify test setup remains isolated under parallel execution and that entity data is actually seeded before queried.
- Inspect usages before changing shared helpers. A shared BaseTests change requires checking all affected test projects.
- Prefer test-specific deterministic setup when the production behavior is correct. Change production code only when the test exposes a real product defect.
- For Quartz failures, inspect the ownership boundary before changing assertions:
  - job implementations commonly convert exceptions into `BackgroundJobResult` instead of rethrowing;
  - listeners may own queue transitions previously performed by jobs;
  - `MergedJobDataMap` is the runtime payload source and must be configured in job/endpoint tests;
  - JSON arrays and objects in `JobDataMap` must round-trip as JSON values, not quoted strings.
- For integration-host boot failures, inspect the first boot exception. A later disposed Autofac scope is often fallout from host termination, not the root cause.
- Keep integration infrastructure internally consistent:
  - keep integration-test Quartz on the in-memory job store: `ConfigureQuartz(integrationTestMode: true)` selects `UseInMemoryStore` instead of the production persistent SQLite `AdoJobStore`. The host turns this on through `IAppRuntimeInfo.IsIntegrationTestMode`, which `BaseContainer.Create` sets for the test process, so do not hand-register a second Quartz store;
  - configure the active `WebApplicationFactory` through `ConfigureWebHost`; do not discard the derived factory returned by `WithWebHostBuilder`;
  - apply `OverrideAppBuildInfo` and runtime overrides during pre-host database/filesystem setup as well as host registration, so both phases resolve identical paths.
- Replacing application-wide `ICommandExecutor` is high risk because boot, shutdown, and endpoint commands share it. Prefer the real executor with a narrowly mocked downstream dependency. If replacement is unavoidable, intercept only the target command and verify boot remains real and successful.

### 3. Apply Focused Fixes

- Make the smallest focused diff that corrects the root cause.
- Preserve existing public APIs unless the user explicitly authorizes an API change.
- Do not use arbitrary waits, test-order dependencies, global mutable state, random data, retries, ignored tests, or broad exception swallowing.
- Verify the token the operation requires: caller cancellation for interruptible work, deliberate `CancellationToken.None` for bounded work or required persistence per `reaparr-backend`. Do not change production token handling to satisfy a mock.
- For strict mocks, configure every interaction in the current production path, including status notifications and scheduler existence/active-key checks. Remove expectations only after tracing confirms ownership moved elsewhere.
- For Quartz contexts whose result is asserted, use a property-capable mock (`SetupProperty`) so production `SetResult(...)` calls are observable.
- Use the owning test skill's harness and assertion contract. For a failing handler test also load `reaparr-command-handler-patterns`; verify the validator and handler together.

### 4. Validate the requested scope

1. Discover the exact failing selector with `find_tests`. After related fixes run backend diagnostics, then that selection plus affected callers and consumers of shared helpers. Don't turn a single reported failure into a solution-wide inventory.
2. For asynchronous jobs, prove completion through the contract’s observable terminal signal (for example, a terminal patch/result), then query persistence through a newly resolved DbContext. Scheduler idleness alone does not prove all queued status persistence completed, and a long-lived EF context may return a stale tracked entity.
3. For failures retained by `run_tests`, use `get_failure_details` with the run ID before considering another execution. Separate runner or build failures from product failures.

## Completion Criteria

Do not claim completion until:

- All tests in the requested scope have completed successfully, with any class-by-class coverage identified separately;
- No task is marked complete while its required verification is failing, partial, or timed out;
- The diagnostic gates in `reaparr-backend` are satisfied for the changes;
- Diagnostic-only edits and rejected hypotheses are reverted;
- The final response distinguishes project-level passes from class-level verification and names the root causes, exact files changed, exact verified counts, timeouts, and unverified scope.

A focused passing test proves only that focused scope. A successful build proves compilation only. Neither permits an “all tests pass” claim.

Do not commit changes unless the user explicitly asks.
