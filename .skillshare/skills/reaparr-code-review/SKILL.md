---
name: reaparr-code-review
description: Use for everyday Reaparr reviews of pending changes, a PR diff, selected findings, a commit range, regressions, completeness, performance or overengineering, including reviewing your own implementation. Read-only unless fixes are explicitly requested.
---

# Reaparr Code Review

Use `reaparr-backend` or `reaparr-frontend` first for each affected layer, then their domain and test skills. This is not the repository-wide improvement backlog (`reaparr-codebase-improvements`), CodeRabbit thread processing (`reaparr-coderabbit-autofix`) or CI repair (`reaparr-autofix-pr`). A review does not authorize edits, staging, commits, publication or responding on GitHub.

## Establish the comparison

- Respect the requested scope. For pending changes include staged, unstaged and relevant new files; inspect overlapping versions together. For “review what you implemented” separate that work from unrelated edits. For submitted findings return a verdict for each, not an unrelated audit.
- For a range identify the actual base and head and confirm the commits included. Check individual intent **and the combined result**: a later fix can invalidate a finding, undo a guard, or expose an interaction. Don't report an intermediate defect as still present. Do not mix pending work into a committed range.
- Read the previous behavior, current implementation, affected consumers and tests. For a PR use the authorized GitHub tooling and bind comments to the reviewed revision. State any missing evidence; a partial diff, stale index or historical conversation is not the current implementation.

## Try to disprove each concern

Trace a supported input or real sequence from entry to observable outcome. Check validation, ownership, existing safeguards and recovery before reporting. Apply the relevant questions below; they are not a quota or a required report outline.

| Dimension | Evidence to seek |
| --- | --- |
| Correctness and regression | What changed for a user, caller or operator on success, failure, cancellation, and an empty result? Which earlier guarantee or explicit requirement is violated? |
| Completeness | Check equivalent overloads, media families, single/batch paths, generated clients, live updates and persisted data. Does the same defect actually reach them? |
| Simplicity and architecture | Identify a removable query, object, fallback, wrapper, state copy or dependency. Name the existing owner that already has the facts. Explain why removing it preserves the contract, comments and diagnostics. Don't trade one clear loop for several passes. |
| Persistence and concurrency | Name the invariant, competing operations, ordering and actual guard. Check affected rows, publication, retries, shutdown and restart. Distinguish scheduled, accepted, committed and observed. Use `reaparr-database-performance` and `reaparr-download-lifecycle` where relevant. |
| Performance | Identify a realistic volume and extra work per request, item, tick or render. Separate a proven unbounded query from an unmeasured speed claim. Check readiness and duplicate requests, not just local execution time. |
| Observability | Follow the original error, severity and correlation to a useful diagnostic without exposing sensitive data or double-counting outcomes. Expected cancellation isn't an unexpected exception. |
| Tests | Would the assertion fail for this exact defect? Check the real boundary, order of events and isolation. A missing test alone is not evidence that production behavior is broken. |

A line that looks risky in isolation is not a finding if the caller prevents the state. Conversely, a passing happy-path test does not exclude a reachable race. Respect settled policies such as SQLite startup recovery. For simplicity-only reviews, lead with what can safely disappear and what must remain, not speculative bug labels.

## Report

Lead with verified findings ordered by impact, one per root cause. Give **severity — consequence** and the file path with its line number, then the trigger, causal evidence, classification (introduced regression, existing issue, or simplification), smallest correction and a discriminating verification case. Use high severity for credible loss, corruption or a blocked core workflow; distinguish limited functional impact from maintenance cost. Separate assumptions, intentional behavior and pre-existing issues from introduced defects.

For submitted feedback use **valid**, **already addressed**, **not applicable** or **needs evidence**, with the deciding fact. Zero findings is valid. State what was reviewed and any evidence gaps. Propose a discriminating check without executing it. If fixes were also requested, limit edits to confirmed in-scope causes and hand them back for review. Follow root `AGENTS.md` **Verification scope** for any separately requested checks. Commit only on explicit instruction.
