---
name: reaparr-autofix-pr
description: Inspect or repair an existing Reaparr PR, GitHub Actions failures, CodeRabbit (CR) feedback and unresolved threads, separately or together. Use for PR autofix, monitoring and delivery of approved batches. Not a general diff review.
metadata:
  triggers:
    - coderabbit.?autofix
    - coderabbit.?auto.?fix
    - autofix.?coderabbit
    - coderabbit.?fix
    - fix.?coderabbit
    - coderabbit.?review
    - review.?coderabbit
    - coderabbit.?issues?
    - show.?coderabbit
    - get.?coderabbit
    - cr.?autofix
    - cr.?fix
    - cr.?review
---

# Reaparr PR repair

One owner coordinates CI and CodeRabbit for an existing PR. Loading the skill grants no writes.
Use root **Verification scope** throughout. A supplied failure or ordinary issue fix is not a request for a delivery loop.

## Choose scope from the request

| Mode | Work | Stop condition |
| --- | --- | --- |
| Inspect | Snapshot requested checks and threads. For a review, verify claims against source and report verdicts. | Report now unless asked to monitor. No form, edits, reruns or mutations. |
| Review repair | Present CodeRabbit findings, implement and deliver only individual approvals. Surface CI failures promptly. | Latest review accounted for and thread decisions reconciled, or report blockers. No CI fixes by implication. |
| CI repair | Diagnose current `dev-test.yml` failures and deliver authorized fixes. Surface review state separately. | Applicable gates green or blocked. Never act on threads in this mode. |
| Combined | Both repair lanes, one decision ledger and one delivery batch per run. | Both conditions met or remaining blockers identified. |

For an explicit combined/autofix request, establish missing CI **implementation, commit and push** permission once for this PR.
Offer local fixes only or diagnosis only instead. Include this choice in the first finding form if findings are available.
If no findings are available, do not wait for the bot to obtain a needed CI decision. Do not expand an explicit single-lane request.
CI approval covers only proven repository failures on this PR, not reviews, unrelated edits, reruns, local checks or a change to intended product behavior.
Review delivery authority comes from [review decisions](review-findings.md), not from CI permission. A cancellation is not consent.

## Bind before editing

1. Follow [GitHub operations](github.md) for identity and evidence. Use the specified open PR or the unique match for the current branch; never pick the first match blindly.
2. Record worktree, repository, upstream, local HEAD, PR number/URL, head repository/branch/SHA, base branch/SHA, mergeability and draft status. CI repair requires base `dev`.
3. Check staged, unstaged, untracked and unpublished work. Warn that remote feedback excludes it. Preserve it; block overlapping edits or a push that would include unapproved commits.
4. Check for an existing delivery owner in the session or active peers. Join by handing over evidence, not by starting a second publisher. Workers never stage, commit, push or mutate GitHub.
5. Conflicting identity, ambiguous target, absent PR or missing access blocks writes. Do not switch branches, stash, reset, rebase, force-push, amend pushed commits or create a PR.

## Keep a private PR ledger

Store one structured ledger in the conversation or a private session artifact, never in the checkout or PR. Keep only identifiers, concise evidence links/signatures, decisions and state; raw logs remain private artifacts. Update it at each decision, failure, handoff and push:

```json
{
  "binding": { "repo": "owner/name", "pr": 0, "url": "", "head_repo": "owner/name", "branch": "", "head_sha": "", "base_branch": "dev", "base_sha": "", "mergeable": "", "draft": false },
  "checkout": { "worktree": "", "upstream": "", "local_head": "", "unrelated_changes": [] },
  "validation": [{ "scope": "", "sha": "", "result": "", "evidence": "" }],
  "owner": "", "mode": "", "grants": [], "pauses": [], "grouping": "",
  "ci": { "workflow": "dev-test.yml", "run": "", "attempt": 0, "handled_jobs": [], "required_jobs": [], "failures": [{ "job": "", "signature": "", "evidence": "", "repair": "", "commit": "" }] },
  "review": { "check_sha": "", "state": "", "reason": "", "threads": [{ "number": 0, "id": "", "root_id": "", "fingerprint": "", "decision": "", "approved_scope": "", "delivered": false, "resolved": false }] },
  "delivery": { "pending_commits": [], "last_confirmed_push": "", "watchers": [], "blocked": [], "timestamps": { "first_failure": "", "first_diagnosis": "", "delivery": "" } },
  "next_action": ""
}
```

Use stable PR/thread/job IDs and causal signatures to deduplicate; update a field only when evidence changes. On resume, load the ledger and any missing instructions, then re-verify volatile binding (remote head/base, mergeability, run attempt/jobs, bot check and changed threads). Compare with the last observation and inspect only deltas. Retain unchanged thread decisions across a head change; discard stale CI results and account for newly identified job IDs. Reconcile same-attempt retained successes without repeating approvals. If identity or evidence conflicts, stop publication and report the exact mismatch. Never infer missing permissions from a summary, previous PR, worker or bot.

## Run both lanes together

1. Snapshot jobs including existing failures, bot status and paginated threads together. For inspection return the requested evidence without starting a repair loop.
2. Use one bounded monitor per head as described in [GitHub operations](github.md). Wake on actionable changes, not successful siblings. Stop obsolete watchers immediately.
3. **CI:** start [failure triage](ci-failures.md) as each terminal failure arrives. Never wait for the bot, remaining jobs or the workflow conclusion to start an authorized repair.
4. **Review:** present new [findings](review-findings.md) immediately, before source investigation. A pending review, defer or manual decision must not stall independent authorized work.
5. Before a blocking form, dispatch substantial independent, already-authorized work when useful. Give workers disjoint paths and the applicable rules, permissions and evidence. Keep small, overlapping or dependent fixes inline.
6. Reconcile after every form, including denial-only rounds. Drain new events and reuse settled results on the same SHA/attempt. Do not restart a settled watch merely because a decision changed.
7. While jobs finish, address equivalent proven defects, check for base movement and conflicts, or prepare delivery. With no actionable work, wait on the monitor. Do not generate status traffic per matrix child.
8. Unexpected new head, attempt, base change or conflict: refresh identity and compare the affected scope. Stop stale delivery. Rebind only when ownership and the new evidence are clear; report conflicting work or a required history change separately.

## Publish one batch

- Load the owning Reaparr layer and specialist skills only for affected work. Trace source, callers and tests, preserve isolation and update affected assertions. Use CI evidence rather than reproducing known failures.
- Follow `reaparr-git-commit`. Confirm binding before the first commit. Stage only owned paths or isolated hunks, inspect each staged scope and associate commits with findings or causal signatures.
- Keep independent CI causes separate. Honor the PR's review grouping. Commit granularity never determines push frequency.
- Run only authorized local checks, once on the combined edits before delivery. Record deferred, unavailable or timed-out checks accurately. CI owns full gates.
- For CI or combined repair, wait to **push**, not to fix: reconcile the terminal run, every applicable job and all known authorized failures. Include ready approved review fixes. Do not push known unresolved authorized defects or push per job. A blocked review item does not authorize or prevent unrelated CI work.
- Review-only delivery does not require waiting for unrelated CI. No changes means no push. No empty commits to start checks.
- Immediately before a normal push, confirm the expected remote SHA, branch, base, mergeability, local commit range and latest review/CI changes. If another owner already delivered, reconcile instead of pushing again. A rejection is a blocker, not permission to rewrite history.
- Confirm the PR head equals the pushed SHA. Start fresh monitoring immediately; resolve delivered exact threads without waiting for green. Repeat only for new evidence.

## Finish once

Report PR/run links and SHA, CI disposition, bot completion or skip reason, current thread decisions and unresolved counts separately.
List distinct causes and commits, local verification actually performed, pending work and specific blockers. A skipped review is not a completed review; a finished review is not a cleared queue.
End monitors on completion, cancellation, timeout or handoff. Leave the PR open. Never merge, auto-merge, change metadata, mark ready, dismiss reviews or post comments/reactions.
