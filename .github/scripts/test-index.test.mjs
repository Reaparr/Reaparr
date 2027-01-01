import assert from 'node:assert/strict';
import { test } from 'node:test';
import { diagnostics, historyForRun, summarize } from './test-index.mjs';
import { budgets, comparison, recommend, timings } from './test-performance.mjs';

const at = seconds => new Date(seconds * 1000).toISOString();
const job = (name, start, end) => ({ name, conclusion: 'success', started_at: at(start), completed_at: at(end) });

test('critical path includes slower preparation, scheduling gaps and downstream inventory, not reporting', () => {
  const values = timings({ created_at: at(0) }, [job('Check-Changes', 2, 4), job('Prepare-Playwright-Host', 4, 20),
    job('Prepare-Playwright-Client', 5, 15), job('Front-End-Integration-Tests (browser-other)', 22, 32),
    job('Front-End-Inventory', 33, 35), job('CI-History', 15, 36), job('CI-Evidence', 36, 39)]);
  assert.deepEqual(values.criticalPath, ['Check-Changes', 'Prepare-Playwright-Host', 'Front-End-Integration-Tests (browser-other)', 'Front-End-Inventory']);
  assert.deepEqual(values.paths.browser, { elapsed: 28, runner: 36 });
  assert.equal(values.queue, 2);
  assert.equal(values.runner, 40);
  const baseline = comparison(values, [values, { ...values, gatesElapsed: 25 }, { workload: 'infra', gatesElapsed: 90 }]);
  assert.deepEqual(baseline.gatesElapsed, { current: 35, baseline: { n: 2, median: 30, p90: 35 }, delta: 5 });
  assert.equal(comparison(values, []).queue.baseline, null);
});

test('budget warnings use consecutive comparable completed runs, not partial runner totals', () => {
  const timing = timings({ created_at: at(0) }, [job('InspectCode (production)', 2, 370), job('Code-Coverage-Report', 5, 45)]);
  const sample = elapsedSeconds => ({ timing, elapsedSeconds, runnerSeconds: 5200 });
  const rows = [sample(430), sample(460), sample(450), sample(390)];
  const report = budgets(timing, [{ timing: { workload: 'frontend' }, elapsedSeconds: 10 }, ...rows]);
  assert.deepEqual(report.workflowSeconds, { target: 420, current: null, baseline: { n: 4, median: 440, p90: 460 }, sustained: true });
  assert.equal(report.totalRunnerSeconds.current, null);
  assert.equal(report.totalRunnerSeconds.baseline.median, 5200);
  assert.equal(report.inspectionSeconds.current, 368);
  assert.equal(report.coverageSeconds.sustained, false);
  assert.equal(report.browserSeconds, undefined);
  assert.equal(budgets(timing, rows.slice(0, 2)).workflowSeconds.sustained, false);
  assert.equal(budgets(timing, [sample(410), ...rows]).workflowSeconds.sustained, false);
  assert.equal(budgets(timing, [sample(null), ...rows]).workflowSeconds.sustained, false);
});

test('prefetched history belongs to one run, attempt, checkout, head and workload', () => {
  const run = { id: 42, run_attempt: 1 };
  const timing = { workload: 'backend' };
  const data = { runId: 42, attempt: 1, checkoutSha: 'merge', headSha: 'head', workload: 'backend',
    history: [{ id: 40, timing: { workload: 'backend', gatesElapsed: 120 } }] };
  const read = receipt => historyForRun(receipt, run, timing, 'head', 'merge');
  assert.equal(read(undefined), null);
  assert.deepEqual(comparison({ ...timing, gatesElapsed: 90 }, read(data).map(row => row.timing)).gatesElapsed,
    { current: 90, baseline: { n: 1, median: 120, p90: 120 }, delta: -30 });
  for (const change of [{ runId: 41 }, { attempt: 2 }, { headSha: 'other' }, { checkoutSha: 'old' },
    { workload: 'frontend' }, { history: null }]) assert.equal(read({ ...data, ...change }), null);
  assert.equal(historyForRun({ ...data, attempt: 2 }, { ...run, run_attempt: 2 }, timing, 'head', 'merge'), null);
});

test('rerun queue, runner time and dependencies exclude retained successes', () => {
  const run = { run_attempt: 2, run_started_at: at(10) };
  const retained = { ...job('Prepare-Playwright-Host', 2, 5), run_attempt: 1 };
  const rerun = { ...job('Front-End-Integration-Tests (browser-other)', 12, 16), run_attempt: 2 };
  const result = timings(run, [retained, rerun]);
  assert.equal(result.queue, 2);
  assert.equal(result.runner, 4);
  assert.deepEqual(result.paths.browser, { elapsed: 4, runner: 4 });
  assert.deepEqual(result.criticalPath, [rerun.name]);
  assert.equal(timings(run, [retained]), null);
});
test('LPT preserves fixture inventory, excludes full stack and rejects isolated timing spikes', () => {
  const run = (cost, third = 'C') => ({ jobs: [{ A: cost, B: 80 }, { [third]: 40 }, { Z: 999 }].map((fixtures, i) => ({
    name: `Front-End-Integration-Tests (${i === 2 ? 'full-stack' : `browser-${i}`})`, conclusion: 'success', report: { fixtures },
  })) });
  const current = run(80);
  current.inventory = { browser: { total: 4, shards: [1, 2, 1] } };
  for (const { report } of current.jobs) report.summary = { total: Object.keys(report.fixtures).length, failed: 0 };
  const history = [run(90), run(100), run(9000), run(10, 'D')];
  const plan = recommend(current, history, 'browser');
  assert.equal(plan.samples, 3);
  assert.equal(plan.rebalance, true);
  assert.deepEqual(plan.proposed, [{ fixtures: ['A'], ms: 100 }, { fixtures: ['B', 'C'], ms: 120 }]);
  assert.equal(recommend(current, [run(9000)], 'browser').rebalance, false);
  assert.equal(recommend(current, [run(90, 'A')], 'browser'), null);
  current.jobs[0].report.fixtures = { B: 80, C: 40 };
  current.jobs[1].report.fixtures = { A: 90 };
  const balanced = recommend(current, history, 'browser');
  assert.deepEqual(balanced.currentMs, [120, 100]);
  assert.equal(balanced.rebalance, false);
  current.jobs[1].report.fixtures = { New: 90 };
  assert.equal(recommend(current, history, 'browser'), null);
  current.jobs[1].report.fixtures = { A: 90 };
  current.jobs[1].conclusion = 'failure';
  assert.equal(recommend(current, history, 'browser'), null);
  current.jobs[1].conclusion = 'success';
  current.jobs.pop();
  assert.equal(recommend(current, history, 'browser'), null);
});

test('diagnostics keep complete project and JSON locations, not extension prefixes', () => {
  const rows = diagnostics(`src/Project.csproj(10,2): error NU1000: missing package
src/config.json:15: error TS1001: invalid config
tests/file.js.map:7: error TS1002: invalid map`, 'build');
  assert.deepEqual(rows.map(row => row.source), ['src/Project.csproj:10', 'src/config.json:15', null]);
});
test('non-test diagnostics retain codes and locations without copying log secrets', () => {
  const data = diagnostics(`2026-01-03T03:04:05Z /runner/src/Foo.cs(38,4): error CS1000 token=private
error NU1000: missing package
warning: Rule.One tests/Test.cs:5: issue
src/ui/Widget.ts(45,2): error TS1234: mismatch
/home/runner/src/ui/Widget.vue
  12:2  error  not used  no-unused-vars
##[error]Generated TypeScript API client is out of date.
##[error]Missing coverage: backend/report
Error: Duplicate or unexpected test in shard`, 'check');
  assert.deepEqual(data.map(row => row.code), ['CS1000', 'NU1000', 'Rule.One', 'TS1234', 'no-unused-vars', 'api-drift', 'missing-coverage', 'inventory']);
  assert.equal(data[0].source, 'src/Foo.cs:38');
  assert.equal(data[4].source, 'src/ui/Widget.vue:12');
  assert.doesNotMatch(JSON.stringify(data), /private/);
});

test('retained jobs do not borrow fresh reports or count as missing evidence', () => {
  const row = { name: 'Front-End-Unit-Tests (1)', conclusion: 'success', run_attempt: 1 };
  const reports = new Map([['frontend-test-results-1', { failures: [] }]]);
  const retained = summarize(row, reports, null, 2);
  assert.equal(retained.evidence, 'retained');
  assert.equal(retained.report, null);
  assert.equal(summarize(row, new Map(), null, 2).evidence, 'retained');
  assert.equal(summarize({ ...row, run_attempt: 2 }, new Map(), null, 2).evidence, 'missing');
});
test('missing reports do not count as clean tests, including after a compiler failure', () => {
  const row = { name: 'Back-End-Integration-Tests (IntegrationTests-other)', conclusion: 'failure', steps: [{ name: 'Build', conclusion: 'failure' }] };
  const result = summarize(row, new Map(), 'tests/Test.cs(1,1): error CS1111: failed');
  assert.equal(result.evidence, 'missing');
  assert.equal(result.failures[0].code, 'CS1111');
  assert.equal(summarize({ ...row, conclusion: 'success' }, new Map()).evidence, 'missing');
  assert.equal(summarize({ name: 'InspectCode (production)', conclusion: 'failure' }, new Map()).evidence, 'unavailable');
});
