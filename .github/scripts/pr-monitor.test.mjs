import assert from 'node:assert/strict';
import { copyFileSync, mkdtempSync, mkdirSync, rmSync, symlinkSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { spawnSync } from 'node:child_process';
import { test } from 'node:test';
import { fileURLToPath } from 'node:url';
import { efficiency, observe } from './pr-monitor.mjs';

const script = fileURLToPath(new URL('./pr-monitor.mjs', import.meta.url));

function recorded({ sha = 'a', attempt = 1, body = 'private review', second = sha, headRepo = 'owner/repo', runRepo = headRepo, membership = [{ number: 1 }] } = {}) {
  return args => {
    assert.deepEqual(args.slice(0, 3), ['api', '--paginate', '--slurp']);
    const path = args[3];
    if (path === 'graphql') return JSON.stringify([sha, second].map((headRefOid, id) => ({ data: { repository: { pullRequest: {
      number: 1, state: 'OPEN', headRefOid, headRefName: 'branch', headRepository: { nameWithOwner: headRepo }, reviewThreads: { nodes: [{ id, comments: { nodes: [
        { databaseId: id + 20, author: { login: 'coderabbitai' }, body: id ? body : 'unchanged', path: 'src/thing.cs' },
      ] } }] },
    } } } })));
    if (path.includes('/workflows/')) return JSON.stringify([{ workflow_runs: [{ id: 8, head_sha: sha, head_branch: 'branch',
      pull_requests: membership, head_repository: { full_name: runRepo }, run_attempt: attempt, status: 'completed', conclusion: 'failure',
      created_at: '2026-01-01T00:00:00Z', run_started_at: '2026-01-01T00:00:01Z', updated_at: '2026-01-01T00:00:03Z' }] }]);
    if (path.includes('/check-runs')) return JSON.stringify([{ check_runs: [{ name: 'CodeRabbit', head_sha: sha, status: 'completed', output: { title: 'Finished', summary: 'private' } }] }]);
    assert.match(path, /attempts\/\d+\/jobs/);
    return JSON.stringify([{ jobs: attempt === 1 ? [{ id: 1, name: 'green', conclusion: 'success', status: 'completed' }] : [] },
      { jobs: [{ id: 10 + attempt, name: 'red', status: 'completed', conclusion: 'failure' }] }]);
  };
}

test('paginated data emits only new failures and changed roots, never raw comments', () => {
  const first = observe({ repo: 'owner/repo', pr: 1 }, recorded());
  assert.equal(first.stop, 'settled');
  assert.equal(first.state.check.title, 'Finished');
  assert.equal(first.state.threads.length, 2);
  assert.doesNotMatch(JSON.stringify(first), /private/);
  assert.equal(first.events.filter(e => e.type === 'job_failed').length, 1);
  assert.deepEqual(observe(first.state, recorded()).events, []);
  const next = observe(first.state, recorded({ body: 'changed' }));
  assert.deepEqual(next.events.map(e => e.type), ['thread']);
  const rerun = observe(next.state, recorded({ attempt: 2 }));
  assert.deepEqual(rerun.state.jobs.map(j => j.id), [12, 1]);
  const updated = observe(rerun.state, recorded({ attempt: 2, sha: 'b' }));
  assert.equal(updated.stop, 'binding-changed');
  assert.deepEqual(updated.state.jobs.map(j => j.id), [12]);
  assert.throws(() => observe(first.state, recorded({ second: 'different' })), /changed during pagination/);
});

test('empty PR membership requires the matching fork and cannot override an explicit PR number', () => {
  const check = options => observe({ repo: 'owner/repo', pr: 1 }, recorded({ headRepo: 'fork/repo', membership: [], ...options }));
  const fork = check({});
  assert.equal(fork.stop, 'settled');
  assert.deepEqual(fork.events.filter(event => event.type === 'job_failed').map(event => event.data.id), [11]);
  assert.equal(check({ runRepo: 'other/repo' }).state.run, null);
  assert.equal(check({ headRepo: 'owner/repo' }).state.run, null);
  assert.equal(check({ membership: [{ number: 2 }] }).state.run, null);
});
test('efficiency uses first and last failed jobs, leaving absent and inverted measures unknown', t => {
  const root = mkdtempSync(join(tmpdir(), 'monitor-efficiency-'));
  t.after(() => rmSync(root, { recursive: true, force: true }));
  const path = join(root, 'session.jsonl');
  assert.equal(efficiency(null, []).status, 'not-requested');
  assert.equal(efficiency(path, []).status, 'unavailable');
  writeFileSync(path, JSON.stringify({ calls: 5, repeatedReads: 2, compactions: 1, repeatedApprovals: 0, pushesToGreen: 1,
    waitMs: 42, investigationMs: null, failureSignatures: ['x', 'x'], firstDiagnosisAt: '2026-01-01T00:00:03Z',
    repairCompletedAt: '2025-01-01T00:00:00Z', pushedAt: '2026-01-01T00:00:10Z' }));
  const read = attempt => args => args[3].includes('/jobs?') ? JSON.stringify([{ jobs: [1, 6].map(s => ({
    id: attempt * 10 + s, name: `job-${s}`, status: 'completed', conclusion: attempt === 1 ? 'failure' : 'success',
    completed_at: `2026-01-01T00:00:0${s}Z`,
  })) }]) : recorded({ attempt })(args);
  const first = observe({ repo: 'owner/repo', pr: 1 }, read(1), path).state;
  const rerun = observe(first, read(2), path).state;
  assert.deepEqual(rerun.jobs.map(job => job.conclusion), ['success', 'success']);
  assert.deepEqual(efficiency(path, rerun.jobs, rerun.failureTimes), { status: 'available', diagnosisMs: 2000, repairMs: null, pushMs: 4000, calls: 5,
    repeatedReads: 2, compactions: 1, repeatedApprovals: 0, pushesToGreen: 1, waitMs: 42, investigationMs: null, distinctFailures: 1 });
  const pushed = observe(rerun, args => {
    if (args[3].includes('/workflows/')) return JSON.stringify([{ workflow_runs: [{ id: 9, head_sha: 'b', head_branch: 'branch',
      pull_requests: [{ number: 1 }], run_attempt: 1, status: 'completed', conclusion: 'success',
      created_at: '2026-01-01T00:00:10Z', updated_at: '2026-01-01T00:00:15Z' }] }]);
    if (args[3].includes('/jobs?')) return JSON.stringify([{ jobs: [{ id: 90, name: 'new', status: 'completed', conclusion: 'success' }] }]);
    return recorded({ sha: 'b' })(args);
  }, path);
  assert.equal(pushed.stop, 'binding-changed');
  assert.deepEqual(pushed.state.jobs.map(job => job.id), [90]);
  assert.deepEqual(efficiency(path, pushed.state.jobs, pushed.state.failureTimes), efficiency(path, rerun.jobs, rerun.failureTimes));
  const nextPath = join(root, 'next.jsonl');
  writeFileSync(nextPath, JSON.stringify({ firstDiagnosisAt: '2026-01-01T00:00:22Z', repairCompletedAt: '2026-01-01T00:00:30Z' }));
  const next = observe(rerun, args => args[3].includes('/jobs?')
    ? JSON.stringify([{ jobs: [{ id: 33, name: 'red', status: 'completed', conclusion: 'failure', completed_at: '2026-01-01T00:00:20Z' }] }])
    : recorded({ attempt: 3 })(args), nextPath).state;
  const metrics = efficiency(nextPath, next.jobs, next.failureTimes);
  assert.equal(metrics.diagnosisMs, 2000);
  assert.equal(metrics.repairMs, 10000);
});

test('monitor rejects checkout state before contacting GitHub', () => {
  const result = spawnSync(process.execPath, [script, '--repo', 'owner/repo', '--pr', '1', '--state', join(process.cwd(), '.monitor-test-state'), '--once'], { encoding: 'utf8' });
  assert.equal(result.status, 2);
  assert.match(result.stderr, /outside the checkout/);
});

test('an external symlink target does not authorize replacing a file inside the checkout', t => {
  const root = mkdtempSync(join(tmpdir(), 'monitor-link-'));
  t.after(() => rmSync(root, { recursive: true, force: true }));
  const checkout = join(root, 'checkout');
  const scripts = join(checkout, '.github/scripts');
  mkdirSync(scripts, { recursive: true });
  const monitor = join(scripts, 'pr-monitor.mjs');
  copyFileSync(script, monitor);
  const target = join(root, 'state.json');
  writeFileSync(target, '{}');
  const link = join(checkout, 'state.json');
  symlinkSync(target, link);
  const result = spawnSync(process.execPath, [monitor, '--repo', 'owner/repo', '--pr', '1', '--state', link], { encoding: 'utf8' });
  assert.equal(result.status, 2);
  assert.match(result.stderr, /outside the checkout/);
});

test('a failed observation emits the last known snapshot, or unknown counts on the initial deadline', t => {
  const root = mkdtempSync(join(tmpdir(), 'monitor-snapshot-'));
  t.after(() => rmSync(root, { recursive: true, force: true }));
  const state = join(root, 'state.json');
  const run = command => {
    writeFileSync(join(root, 'gh'), `#!/bin/sh\n${command}\n`, { mode: 0o700 });
    const result = spawnSync(process.execPath, [script, '--repo', 'owner/repo', '--pr', '1', '--state', state, '--watch', '--duration', '1'],
      { encoding: 'utf8', env: { ...process.env, PATH: `${root}:${process.env.PATH}` } });
    assert.equal(result.status, 2);
    return JSON.parse(result.stdout);
  };
  assert.deepEqual(run('exec sleep 5'), { type: 'snapshot', reason: 'deadline', repo: 'owner/repo', pr: 1, unresolved: null });
  writeFileSync(state, JSON.stringify({ repo: 'owner/repo', pr: 1, run: { id: 8 }, threads: [{ resolved: false }] }));
  assert.deepEqual(run('exit 1'), { type: 'snapshot', reason: 'read-failure', repo: 'owner/repo', pr: 1, run: { id: 8 }, unresolved: 1 });
});
test('monitor rejects state bound to a different PR', () => {
  const root = mkdtempSync(join(tmpdir(), 'pr-monitor-'));
  const bin = join(root, 'bin');
  const state = join(root, 'state.json');
  mkdirSync(bin);
  const gh = join(bin, 'gh');
  writeFileSync(gh, '#!/bin/sh\nif [ "$1" = "auth" ]; then exit 0; fi\nprintf \'unexpected gh call\' >&2\nexit 1\n', { mode: 0o700 });
  writeFileSync(state, JSON.stringify({ repo: 'owner/repo', pr: 2 }));
  try {
    const result = spawnSync(process.execPath, [script, '--repo', 'owner/repo', '--pr', '1', '--state', state, '--once'], { encoding: 'utf8', env: { ...process.env, PATH: `${bin}:${process.env.PATH}` } });
    assert.equal(result.status, 2);
    assert.match(result.stderr, /bound to another repository or PR/);
    assert.doesNotMatch(result.stderr, /unexpected gh call/);
  } finally { rmSync(root, { recursive: true, force: true }); }
});
