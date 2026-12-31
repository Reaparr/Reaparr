import assert from 'node:assert/strict';
import { mkdtempSync, mkdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { spawnSync } from 'node:child_process';
import { test } from 'node:test';
import { fingerprints } from './test-fingerprint.mjs';
import { fileURLToPath } from 'node:url';

const script = fileURLToPath(new URL('./test-evidence.mjs', import.meta.url));

function run(args, env = {}) {
  return spawnSync(process.execPath, [script, ...args], { encoding: 'utf8', env: { ...process.env, GITHUB_STEP_SUMMARY: '', ...env } });
}

function report(status, message, timestamp, sha = 'a'.repeat(40)) {
  return { commitSha: sha, timestamp, assemblyName: 'unit-shard-1', summary: { total: 1, passed: status === 'passed' ? 1 : 0, failed: status === 'passed' ? 0 : 1 }, groups: [{ className: 'WidgetTests', tests: [{ id: 'WidgetTests.Check', displayName: 'Check', methodName: 'Check', status, durationMs: 30, exception: { type: 'ExampleException', message, stackTrace: 'at WidgetTests.cs:line 42' }, sourceRelativePath: 'tests/WidgetTests.cs', lineNumber: 42 }] }] };
}

function save(root, name, data) {
  const dir = join(root, name);
  mkdirSync(dir, { recursive: true });
  writeFileSync(join(dir, 'run.tunit-report.json'), JSON.stringify(data));
}

test('job report writes compact JSON and safe GitHub summary with failure location and signature', () => {
  const root = mkdtempSync(join(tmpdir(), 'test-evidence-'));
  try {
    save(root, 'TestResults', report('error', 'bad | **thing** https://example.com/a?token=ghp_abcdefghijklmnopqrstuvwxyz123456', '2026-01-01T00:00:00Z'));
    const summary = join(root, 'summary.md');
    const result = run(['browser-admp', join(root, 'TestResults')], { GITHUB_STEP_SUMMARY: summary });
    assert.equal(result.status, 0, result.stderr);
    const json = JSON.parse(readFileSync(join(root, 'TestResults', 'test-evidence.json'), 'utf8'));
    assert.equal(json.failures[0].source, 'tests/WidgetTests.cs:42');
    assert.match(json.failures[0].signature, /^[a-f0-9]{16}$/);
    const markdown = readFileSync(summary, 'utf8');
    assert.match(markdown, /bad thing/);
    assert.doesNotMatch(markdown, /https?:|ghp_|token=|\*\*/);
  } finally { rmSync(root, { recursive: true, force: true }); }
});

test('history groups executions by test identity and reports signatures, duration and same-SHA recovery', () => {
  const root = mkdtempSync(join(tmpdir(), 'test-evidence-history-'));
  try {
    const sha = 'b'.repeat(40);
    save(root, 'artifact-one', report('error', 'first failure', '2026-01-01T00:00:00Z', sha));
    save(root, 'artifact-two', report('passed', '', '2026-01-01T00:01:00Z', sha));
    const result = run(['--history', root]);
    assert.equal(result.status, 0, result.stderr);
    const data = JSON.parse(result.stdout);
    assert.equal(data.tests.length, 1);
    assert.equal(data.tests[0].executions, 2);
    assert.equal(data.tests[0].sameShaRecovery, true);
    assert.equal(data.tests[0].failureRate, 0.5);
    assert.equal(data.tests[0].sourceChanged, false);
    assert.equal(data.tests[0].durationMs.median, 30);
    assert.equal(data.tests[0].distinctSignatures.length, 1);
  } finally { rmSync(root, { recursive: true, force: true }); }
});

test('nested job metadata takes precedence over merge SHAs and stack frames point to test code', () => {
  const root = mkdtempSync(join(tmpdir(), 'test-evidence-runs-'));
  try {
    for (const [index, status] of ['error', 'error', 'passed'].entries()) {
      const dir = join(root, `artifact-${index}`);
      const data = report(status, 'failed', '31 Dec 2026, 19:02:10 UTC', String(index).repeat(40));
      data.groups[0].tests[0].exception.stackTrace = 'in /_/src/Matcher.cs:line 8\nin /repo/tests/WidgetTests.cs:line 55';
      save(dir, 'Widget', data);
      writeFileSync(join(dir, 'test-evidence.json'), JSON.stringify({ artifact: `job-${index}`, commitSha: 'b'.repeat(40), timestamp: `2026-12-31T19:0${index}:00Z` }));
    }
    const [row] = JSON.parse(run(['--history', root]).stdout).tests;
    assert.deepEqual(row.failures.map(f => f.artifact), ['job-0', 'job-1']);
    assert.equal(row.failures[0].source, 'tests/WidgetTests.cs:55');
    assert.equal(row.sameShaRecovery, true);
    assert.equal(row.lastFailure, '2026-12-31T19:01:00.000Z');
    assert.equal(row.sameCheckoutRecovery, false);
    assert.equal(row.failures[0].checkoutSha, '0'.repeat(40));
    assert.equal(row.failures[0].sha, 'b'.repeat(40));
  } finally { rmSync(root, { recursive: true, force: true }); }
});

test('causal keys group missing directories without conflating assertions or locations', () => {
  const missing = (file, id, line = 115) => fingerprints('test', 'System.IO.DirectoryNotFoundException',
    `Missing '/home/runner/work/repo/src/dist/${file}'.`, `tests/Receiver.cs:${line}`, id);
  const a = missing('a.js', 'first'), b = missing('b.js', 'second');
  assert.notEqual(a.signature, b.signature);
  assert.equal(a.causalSignature, b.causalSignature);
  assert.notEqual(a.causalSignature, missing('a.js', 'first', 42).causalSignature);
  const assertion = message => fingerprints('test', 'Assertion', message, 'tests/X.cs:1', 'case').causalSignature;
  assert.equal(assertion('localhost:8842 /tmp/abc/log pid=42'), assertion('localhost:2030 /tmp/xyz/log pid=90'));
  assert.notEqual(assertion('Expected 2, got 3'), assertion('Expected 2, got 4'));
});

test('missing SHAs cannot establish recovery', () => {
  const root = mkdtempSync(join(tmpdir(), 'test-evidence-unknown-'));
  try {
    save(root, 'one', report('error', 'failed', '31 Dec 2026, 19:02:10 UTC', null));
    save(root, 'two', report('passed', '', '1 Jan 2027, 00:01:00 UTC', null));
    const [row] = JSON.parse(run(['--history', root]).stdout).tests;
    assert.equal(row.sameShaRecovery, false);
    assert.equal(row.sourceChanged, null);
  } finally { rmSync(root, { recursive: true, force: true }); }
});

test('Vitest assertion and suite failures point to the client file', () => {
  const root = mkdtempSync(join(tmpdir(), 'test-evidence-vitest-'));
  try {
    writeFileSync(join(root, 'vitest.json'), JSON.stringify({ testResults: [
      { name: '/repo/src/AppHost/ClientApp/tests/a.test.ts', status: 'failed', assertionResults: [
        { fullName: 'Media loads', status: 'failed', failureMessages: ['Expected 42'] },
      ] },
      { name: '/repo/src/AppHost/ClientApp/tests/b.test.ts', status: 'failed', assertionResults: [], message: 'Import error' },
    ] }));
    const result = run(['frontend-test-results-1', root]);
    assert.equal(result.status, 0, result.stderr);
    const { failures } = JSON.parse(readFileSync(join(root, 'test-evidence.json')));
    assert.deepEqual(failures.map(item => [item.source, item.evidence]), [
      ['src/AppHost/ClientApp/tests/a.test.ts', 'Expected 42'], ['src/AppHost/ClientApp/tests/b.test.ts', 'Import error'],
    ]);
  } finally { rmSync(root, { recursive: true, force: true }); }
});

test('missing or malformed reports cannot become a successful evidence artifact', () => {
  const root = mkdtempSync(join(tmpdir(), 'test-evidence-missing-'));
  try {
    const result = run(['missing-artifact', root]);
    assert.notEqual(result.status, 0);
    assert.match(result.stderr, /No test reports found/);
    writeFileSync(join(root, 'bad.tunit-report.json'), '{');
    assert.notEqual(run(['malformed', root]).status, 0);
  } finally { rmSync(root, { recursive: true, force: true }); }
});
