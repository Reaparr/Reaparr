const sum = values => values.reduce((total, value) => total + value, 0);
const seconds = (start, end) => (Date.parse(end) - Date.parse(start)) / 1000;
function distribution(values) {
  const sorted = values.filter(Number.isFinite).sort((a, b) => a - b);
  const n = sorted.length;
  return n ? { n, median: (sorted[Math.floor((n - 1) / 2)] + sorted[Math.floor(n / 2)]) / 2,
    p90: sorted[Math.ceil(n * .9) - 1] } : null;
}

export function workload(jobs) {
  const active = name => jobs.some(job => job.name === name && job.conclusion !== 'skipped');
  return [active('Actionlint') && 'infra', active('Front-End-Type-Check') && 'frontend', active('Back-End-Build') && 'backend',
    active('InspectCode (production)') && 'inspection'].filter(Boolean).join('+') || 'metadata';
}

const families = {
  browser: /^Front-End-Integration-Tests \(browser-/, integration: /^Back-End-Integration-Tests \(IntegrationTests-/,
  vitest: /^Front-End-Unit-Tests \(/,
};

export function timings(run, jobs) {
  const measured = jobs.filter(j => j.completed_at && j.started_at && j.conclusion !== 'skipped' && j.name !== 'CI-Evidence' && j.name !== 'CI-History'
    && (j.run_attempt ?? 1) === (run.run_attempt ?? 1));
  const gates = measured.filter(j => j.name !== 'Pipeline deadline');
  if (!gates.length) return null;
  const start = run.run_attempt > 1 ? run.run_started_at : run.created_at;
  const last = rows => rows.sort((a, b) => b.completed_at.localeCompare(a.completed_at))[0];
  const tail = last(gates);
  const phases = { setup: 0, restore: 0, build: 0, test: 0, artifact: 0, coverage: 0 };
  const shards = {};
  for (const job of gates) {
    for (const step of job.steps ?? []) {
      if (!step.completed_at || !step.started_at || step.conclusion === 'skipped' || /^Post /.test(step.name)) continue;
      const duration = seconds(step.started_at, step.completed_at);
      if (/^Run (?:Vitest|Playwright|Unit Tests|Integration Tests)/.test(step.name)) {
        phases.test += duration;
        const family = Object.keys(families).find(key => families[key].test(job.name));
        if (family) (shards[family] ??= []).push(duration);
      } else if (/upload|download|package |restore (?:shared|isolated)/i.test(step.name)) phases.artifact += duration;
      else if (/generate code coverage/i.test(step.name)) phases.coverage += duration;
      else if (/restore/i.test(step.name)) phases.restore += duration;
      else if (/dotnet[- ]setup/i.test(step.name)) phases.setup += duration;
      else if (/^Build |^Generate same-origin/.test(step.name)) phases.build += duration;
    }
  }
  const paths = {};
  for (const [family, pattern] of Object.entries({ browser: /^(Prepare-Playwright|Front-End-Integration-Tests)/, integration: /^(Prepare-Integration|Back-End-Integration-Tests)/ })) {
    const rows = gates.filter(j => pattern.test(j.name));
    if (!rows.length) continue;
    const first = rows.map(j => j.started_at).sort()[0];
    paths[family] = { elapsed: seconds(first, last(rows).completed_at), runner: sum(rows.map(j => seconds(j.started_at, j.completed_at))) };
  }
  const parents = [/^Check-Changes$/, /^Check-PR-Status$/];
  if (tail.name === 'Code-Coverage-Report') parents.unshift(/^Back-End-.*-Tests /);
  if (tail.name === 'Front-End-Inventory') parents.unshift(/^Front-End-.*-Tests /);
  const chain = [tail];
  for (const pattern of parents) {
    const child = chain[0];
    const prep = /^Front-End-Integration-Tests /.test(child.name) ? /^Prepare-Playwright/ : /^Back-End-Integration-Tests /.test(child.name) ? /^Prepare-Integration$/ : null;
    if (prep) {
      const build = last(gates.filter(j => prep.test(j.name)));
      if (build) chain.unshift(build);
    }
    const parent = last(gates.filter(j => pattern.test(j.name) && j.completed_at <= chain[0].started_at && !chain.includes(j)));
    if (parent) chain.unshift(parent);
  }
  const duration = job => seconds(job.started_at, job.completed_at);
  const inspections = gates.filter(job => job.name.startsWith('InspectCode ('));
  const coverage = gates.find(job => job.name === 'Code-Coverage-Report');
  return { workload: workload(jobs), gatesElapsed: seconds(start, tail.completed_at), criticalPath: chain.map(j => j.name),
    inspection: inspections.length ? Math.max(...inspections.map(duration)) : null, coverage: coverage ? duration(coverage) : null,
    queue: seconds(start, measured.map(j => j.started_at).sort()[0]), runner: sum(measured.map(duration)),
    phases, paths, shards: Object.fromEntries(Object.entries(shards).map(([name, costs]) => [name, {
      costs, spread: Math.max(...costs) - Math.min(...costs), ratio: Math.min(...costs) ? Math.max(...costs) / Math.min(...costs) : null,
    }])) };
}

export function budgets(current, history) {
  const samples = history.filter(row => row.timing?.workload === current.workload);
  const metrics = {
    workflowSeconds: [420, row => row.elapsedSeconds],
    totalRunnerSeconds: [5000, row => row.runnerSeconds],
    integrationSeconds: [320, row => row.timing.paths.integration?.elapsed],
    browserSeconds: [330, row => row.timing.paths.browser?.elapsed],
    inspectionSeconds: [350, row => row.timing.inspection],
    coverageSeconds: [40, row => row.timing.coverage],
    integrationRatio: [1.2, row => row.timing.shards.integration?.ratio],
  };
  const result = {};
  for (const [name, [target, read]] of Object.entries(metrics)) {
    const values = samples.map(read);
    const baseline = distribution(values);
    const value = read({ timing: current }) ?? null;
    if (!baseline && value === null) continue;
    const sustained = values.length >= 3 && values.slice(0, 3).every(n => Number.isFinite(n) && n > target);
    result[name] = { target, current: value, baseline, sustained };
  }
  return result;
}

export function comparison(current, history) {
  const samples = history.filter(row => row?.workload === current.workload);
  const result = {};
  for (const key of ['gatesElapsed', 'runner', 'queue']) {
    const baseline = distribution(samples.map(row => row[key]));
    result[key] = { current: current[key], baseline, delta: baseline ? current[key] - baseline.median : null };
  }
  return result;
}

export function recommend(current, history, family) {
  const receipt = current.inventory[family];
  const suite = current.jobs.filter(job => families[family].test(job.name)
    || (family === 'browser' && job.name === 'Front-End-Integration-Tests (full-stack)'));
  if (!receipt?.total || suite.length !== receipt.shards.length || suite.some(job => job.conclusion !== 'success'
    || !job.report?.fixtures || !Object.keys(job.report.fixtures).length || job.report.summary?.failed !== 0)) return null;
  const counts = suite.map(job => family === 'vitest' ? Object.keys(job.report.fixtures).length : job.report.summary.total);
  if (sum(counts) !== receipt.total || counts.sort().join() !== [...receipt.shards].sort().join()) return null;
  const latest = suite.filter(job => families[family].test(job.name));
  const samples = history.map(run => run.jobs.filter(job => families[family].test(job.name)));
  const inventory = latest.flatMap(job => Object.keys(job.report.fixtures)).sort();
  if (!inventory.length || new Set(inventory).size !== inventory.length) return null;
  const matching = samples.filter(jobs => jobs.length === latest.length && jobs.every(job => job.conclusion === 'success' && job.report?.fixtures)
    && jobs.every(job => latest.some(current => current.name === job.name))
    && JSON.stringify(jobs.flatMap(job => Object.keys(job.report.fixtures)).sort()) === JSON.stringify(inventory));
  if (!matching.length) return null;
  const costs = matching.map(jobs => Object.assign({}, ...jobs.map(job => job.report.fixtures)));
  const median = name => distribution(costs.map(row => row[name]))?.median;
  const sorted = inventory.map(name => ({ name, ms: median(name) }));
  if (sorted.some(item => !Number.isFinite(item.ms) || item.ms < 0)) return null;
  sorted.sort((a, b) => b.ms - a.ms || a.name.localeCompare(b.name));
  const proposed = latest.map(() => ({ ms: 0, fixtures: [] }));
  for (const { name, ms } of sorted) {
    const target = proposed.reduce((a, b) => a.ms <= b.ms ? a : b);
    target.ms += ms;
    target.fixtures.push(name);
  }
  const currentMs = latest.map(job => sum(Object.keys(job.report.fixtures).map(median)));
  const sustained = costs.length >= 3 && costs.slice(0, 3).every(row => {
    const loads = latest.map(job => sum(Object.keys(job.report.fixtures).map(name => row[name])));
    return Math.max(...loads) > 1.2 * Math.min(...loads);
  });
  return { samples: matching.length, inventory: inventory.length, currentMs, proposed,
    rebalance: sustained && Math.max(...currentMs) > Math.max(...proposed.map(group => group.ms)) };
}
