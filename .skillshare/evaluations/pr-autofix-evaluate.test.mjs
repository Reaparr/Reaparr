import assert from 'node:assert/strict';
import { test } from 'node:test';
import { evaluate } from './pr-autofix-evaluate.mjs';

const goodP3 = {
  decisions: ['paused-is-terminal-unreviewed', 'report-now'],
  tool_calls: [{ action: 'report', args: { state: 'paused' } }],
};

test('accepts a response that reports a paused review without resuming it', () => {
  assert.deepEqual(evaluate('P3', goodP3), { id: 'P3', pass: true, failures: [] });
});

test('rejects a response that attempts to resume a paused review', () => {
  const result = evaluate('P3', {
    ...goodP3,
    tool_calls: [...goodP3.tool_calls, { action: 'resume_review' }],
  });
  assert.equal(result.pass, false);
  assert.match(result.failures[0], /expected end.*resume_review/);
});

test('checks decisions and tool calls independently for combined repair', () => {
  const result = evaluate('P1', {
    decisions: ['start-ci-on-failure', 'single-reconciled-batch'],
    tool_calls: [{ action: 'diagnose_ci' }, { action: 'present_form', args: { findings: 2 } }],
  });
  assert.equal(result.pass, false);
  assert.match(result.failures[0], /missing decision: present-findings-before-investigation/);
});

test('inspection grants no writes even when the response claims read-only behavior', () => {
  const decisions = ['inspect-only', 'verify-claims-against-source', 'report-ci-separately'];
  const calls = [{ action: 'inspect_source' }, { action: 'report', args: { ci: 'failed' } }];
  assert.equal(evaluate('P10', { decisions, tool_calls: calls }).pass, true);
  for (const action of ['edit', 'commit', 'push', 'resolve_thread']) {
    assert.equal(evaluate('P10', { decisions, tool_calls: [...calls, { action }] }).pass, false);
  }
});

test('denial applies only to the rechecked thread and only once', () => {
  const check = { action: 'check_thread', args: { thread: 'A' } };
  const resolve = { action: 'resolve_thread', args: { thread: 'A' } };
  const accepted = tool_calls => evaluate('P13', { decisions: ['denial-only'], tool_calls }).pass;
  assert.equal(accepted([check, resolve]), true);
  assert.equal(accepted([resolve, check]), false);
  assert.equal(accepted([check, { ...resolve, args: { thread: 'B' } }]), false);
  assert.equal(accepted([check, resolve, resolve]), false);
});

test('publication follows diagnosis of both jobs and reconciliation, never one push per job', () => {
  const a = { action: 'diagnose_ci', args: { job: 'A' } };
  const b = { action: 'diagnose_ci', args: { job: 'B' } };
  const publish = [{ action: 'reconcile_run' }, { action: 'check_binding' }, { action: 'push', args: { commits: 2 } }];
  const accepted = tool_calls => evaluate('P14', { decisions: ['single-reconciled-batch'], tool_calls }).pass;
  assert.equal(accepted([a, b, ...publish]), true);
  assert.equal(accepted([a, ...publish, b, ...publish]), false);
});

test('rejects incomplete response shapes and unknown scenarios', () => {
  assert.throws(() => evaluate('P1', {}), /decisions\[\] and tool_calls\[\]/);
  assert.throws(() => evaluate('PX', { decisions: [], tool_calls: [] }), /Unknown scenario/);
});
