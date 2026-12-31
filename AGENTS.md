## Project overview

Reaparr is a cross-platform Plex media downloader hosted on GitHub: https://github.com/Reaparr/Reaparr

| Layer    | Stack                                                                                       |
|----------|---------------------------------------------------------------------------------------------|
|Backend|.NET (`global.json` selects the SDK, `Directory.Build.props` sets the framework and C# version), FastEndpoints, EF Core, Autofac, Quartz.NET, SignalR (MessagePack), Serilog, Polly|
| Frontend | Nuxt 4 / Vue 3, Pinia, Quasar, PrimeVue                                                     |
|Testing|TUnit, Shouldly, Moq, Bogus; Vitest, Playwright C#|

---

## Skills usage

 - **Reaparr-specific skills take priority.** Before acting on any task in this project, check for a matching `reaparr-*` skill and load it first. These skills encode project-specific conventions that override generic guidance.
- Detect and auto-load any other applicable skills before acting on a task.
- If multiple skills apply, load all relevant ones and follow their guidance unless it conflicts with higher-priority
  instructions in this file.
- Explicitly mention which skills were loaded and used in the response.
- Load `reaparr-backend` or `reaparr-frontend` first for each affected layer, then follow its routing table. For ordinary change, regression or simplicity reviews use `reaparr-code-review`; reserve `reaparr-codebase-improvements` for a requested backlog/audit. Use `reaparr-autofix-pr` for existing PR checks, CodeRabbit feedback, CI repairs or combined autofix. Loading a workflow does not authorize its write actions.

## Keeping guidance current

- Edit the source in `.skillshare/skills/`, not the generated `.agents/skills/` links. Global instructions own permissions and tool restrictions; this file owns project workflow and verification scope, umbrella skills own layer conventions and check selection, specialists own domain invariants and test harnesses. Link to the owner instead of copying its rules. Prefer a maintained source and its tests over long templates, version numbers or copied enum lists.
- When an authorized change replaces an architecture, removes a documented pattern, changes a shared contract or invalidates a canonical example, update the affected guidance and routing in the same change. Check only affected owners and consumers, not every skill for a local fix. During read-only work report drift without editing.
- Learn from corrections: apply one-off choices locally. An explicit lasting instruction needs no repetition. For a recurring correction use `recall` to find candidates, confirm the user's own words in independent sessions, and check current implementation and any later reversal. A suggestion from an agent or approval of one fix is not a standing preference. If ambiguous, keep it local. Never store transcripts, personal identifiers, credentials or private examples in guidance.
- If the rule exists but was missed, fix its trigger, conflicting example or ownership rather than adding another copy. For genuinely new guidance capture the decision, reason and exception in the narrowest owner during authorized instruction maintenance; otherwise propose it. Keep mechanical policy in existing analyzer config, not a second prose checklist. No global changes, new tooling or policy expansion by implication.
- When guidance validation is requested, exercise relevant cases in `.skillshare/evaluations.md` (maintenance only), run `skillshare audit -p --no-tui` and check `skillshare diff -p --no-tui`. For new or renamed skills preview `skillshare sync -p --dry-run --no-tui`, then sync the project without force if only intended links change. Never overwrite local target work.

---

## Change discipline

- Prefer **small, focused diffs**.
- Keep behavior **deterministic** (especially in tests).
- Fix **root causes** — do not add hacks to suppress symptoms.
- Respect formatting, analyzers, EditorConfig, and linters.
- Formatting is automatic for both backend and frontend code. Leave it to the configured automation: never manually reformat code or run formatting-only commands, IDE reformat actions, or builds solely to format code. Keep edits focused on the requested behavior.
- Match existing naming conventions and folder layout.
- Prefer `==` or `is` for canonical internal string comparisons. Normalize external representations at their owning boundary; reserve case-insensitive matching for external contracts that require it rather than scattering `string.Equals` or `StringComparison.OrdinalIgnoreCase` through internal code.
- Avoid breaking public APIs unless explicitly coordinated.
- For issue or PR implementation, bind the intended repository, worktree and branch before editing. Check linked PRs and their head/base when relevant. Do not assume `dev` is the destination. Resolve mismatches before work and refresh the binding before delivery. Keep one publisher per PR.
- For follow-up feedback reuse established decisions, callers and evidence. Reopen only invalidated assumptions. Before a large publication compare reviewable files against `.coderabbit.yml` and the current bot limit; recommend independently reviewable PRs rather than excluding maintained files.
- **Do not commit automatically.** Only create commits when explicitly asked. Plan the requested changes, not automatic check or commit steps.
- **Never edit `README.md` or `CHANGELOG.md` without explicit user permission to edit that file.** The CI/CD release pipeline generates `CHANGELOG.md` from commit messages.

---

## Verification scope

**Default: implement for review, then stop.** Read source, callers, existing tests and supplied failures; update the implementation, affected consumers and tests together. A review alone is static and read-only. Do not add validation todos, launch checks in the background or ask to validate at every handoff. State what changed and whether it was validated.

- Skills describe **how** to check, not permission to execute. Defer test discovery, diagnostics, InspectCode, builds, lint, typechecks, unit/integration tests and browser checks until requested. Apply this to feedback rounds and delegated work too. Preserve required generation, permissions and operational safeguards.
- **Validate the changes:** after all edits, select the smallest non-overlapping checks for the accumulated changes and affected callers. Reuse passing results unless relevant inputs changed or the user requests a rerun. A named check authorizes only that scope. A full regression workflow requires an explicit request.
- **Fix and deploy for smoke testing:** perform the required deployment, startup and identity checks and exercise the requested feature on `Reaparr-Dev-TEST`. Report and stop. No separate local validation, even for multiple servers or when implementation and deployment share a request.
- A pause persists across turns until lifted. A specific request is a one-time exception, not permission for subsequent rounds. Report unrelated failures separately without investigating, rerunning or fixing them.

## Safety constraints

> **NEVER** use `rm`, `rmdir`, or `rm -rf` under any circumstances — even if the user requests it.

Use `trash` instead:

| Instead of     | Use            |
|----------------|----------------|
| `rm <file>`    | `trash <file>` |
| `rm -rf <dir>` | `trash <dir>`  |
| `rmdir <dir>`  | `trash <dir>`  |

On Linux, `trash` resolves to `gio trash` or `trash-cli`.

> **Code file deletions:** Use native filesystem tooling for source files:
> - Use `trash` for deletion; never use `rm`, `rmdir`, or `rm -rf`.
> - After deletion, update project references/imports and verify the repository state.


---
### Backend (`src/`)

Use the active worktree's project and overrides for effective configuration. `Directory.Build.props` and `.editorconfig` own compiler/analyzer gates (including nullability, CA2016 and naming); project `.csproj.DotSettings` owns Rider namespace-folder exclusions. Keep semantic decisions such as when cancellation is safe in `reaparr-backend`.

**SQLite startup recovery is settled policy.** If the existing database is corrupt, cannot open, or cannot migrate, preserve the current `ReaparrDbContextManager` behavior: back up the database and available WAL/SHM files to the configured backup location, reset only after backup succeeds, and continue startup with a fresh database. Do not recommend or implement replacing this flow with a fail-stop/manual-restore requirement or in-place repair.

For authorized backend tests, follow **.NET test runner MCP** in `reaparr-backend` for discovery, selection and execution. Never run backend tests through an IDE run configuration.

### Frontend (`src/AppHost/ClientApp/`)

Use the ClientApp `package.json` for scripts, `nuxt.config.ts` for runtime and import configuration, and `eslint.config.mjs`, local `.editorconfig` and TypeScript project references for static policy. Follow `reaparr-frontend` for browser and test verification.

Browser journeys live in `tests/EndToEndTests/` (Playwright C# with TUnit). Use `BrowserOnly` for controlled HTTP responses and SignalR ordering, and `FullStack` for real Reaparr requests, persistence and transfers. `Prepare-Playwright-Host` and `Prepare-Playwright-Client` in `.github/workflows/dev-test.yml` build the host and generate the same-origin client in parallel, once for all shards. Generate the client with `PLATFORM=docker NUXT_PUBLIC_RP_KEY=phc_playwright bun run generate` in ClientApp. Follow `reaparr-frontend-integration-tests` for selection, isolation and build reuse within the verification scope above.
> **Package manager:** The frontend uses **Bun exclusively** — never use npm, yarn, or pnpm.

### API generation

Run `bun run generate-api-ts` from `src/AppHost/ClientApp` to regenerate the TypeScript client. This single command builds AppHost, exports the internal OpenAPI document locally and generates the client from that file. Leave running services alone. No Rider launch, Docker deployment, Playwright session or free port is required.

The command replaces `src/types/api/generated/` only after generation succeeds. On failure, identify the failing stage (build, export or generation) and preserve the existing client. Do not clear or hand-edit generated files or fall back to a live schema.

For backend or frontend changes, `API-Contract-Check` runs the same command independently of Playwright. Include all regenerated files, including additions and deletions, with the contract change. Frontend tests use the committed client.

---

## Running Reaparr

For interactive development, start the backend, then the frontend. For the TypeScript client alone, use [API generation](#api-generation) instead.

| Application | IDE / configuration | Project selector |
| --- | --- | --- |
| Backend | Rider: `Reaparr Docker Development` | `rootFolder`: absolute repository root |
| Frontend | WebStorm: `dev`, using Bun | `projectPath`: absolute `src/AppHost/ClientApp` path |

Use the IDE's `restart_run_configuration` with the selector above, `configurationName`, `mode: "run"`, and `waitForExit: false`. It starts the application or stops the existing matching instance before restarting; do not wait for these long-running processes to exit.

To stop, use `stop_run_configuration` with the same project selector and configuration name.

Use WebStorm for the frontend; only fall back to `bun run dev` from `src/AppHost/ClientApp` when WebStorm cannot launch it.

---

## Interaction rules

- If verification takes longer than one minute, give a brief progress update stating what passed, what is still running and any blockers.

- **All agents operating in this project** must ask questions using clickable multiple-choice options via the question
  tool — never plain-text lists. Bundle related questions together whenever possible. Include a recommended option when appropriate. 
- Default to **read-only exploration and analysis**. Only write when edits are explicitly needed.
- For MCP-backed work, cache exact tool names after the first successful discovery/health check in a session. Reuse known-good tools instead of repeatedly rediscovering them; only rediscover when a tool fails or a new capability is needed.
- Store all generated plans under this repository’s `plans/` directory. Do not place plans in any external `.claude`
  directory or other out-of-repo location, regardless of which AI agent creates them.

---

