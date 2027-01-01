import { execFileSync } from 'node:child_process';
import { appendFileSync, existsSync, readFileSync, readdirSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { fingerprints } from './test-fingerprint.mjs';
import { budgets, comparison, recommend, timings, workload } from './test-performance.mjs';

const env = process.env;
const api = (path, args = []) => execFileSync('gh', ['api', `repos/${env.GITHUB_REPOSITORY}/actions/${path}`, ...args],
  { timeout: 20000, maxBuffer: 16 * 1024 * 1024, stdio: ['ignore', 'pipe', 'pipe'] });
const list = (path, field) => JSON.parse(api(`${path}?per_page=100`, ['--paginate', '--slurp'])).flatMap(page => page[field]);
const optional = fn => { try { return fn(); } catch { return null; } };

export function diagnostics(log, step) {
  const errors = new Map();
  let file = null;
  for (const raw of log.split('\n')) {
    const line = raw.replace(/^\S+Z\s+/, '').replace(/\x1b\[[0-9;]*m/g, '').trim();
    if (/^(?:##\[command\]|echo |printf |\$)/.test(line)) continue;
    const path = line.match(/\b((?:src|tests|tools)\/[\w./-]+\.(?:csproj|cs|ts|vue|json|js|mjs))(?=$|[\s(:,\]])(?:[(:](\d+))?/)?.slice(1);
    if (path) file = path[0];
    const code = line.match(/\b((?:CS|NU|MSB|TS|NETSDK|CA|RCS)\d{3,})\b/)?.[1]
      ?? line.match(/^(?:warning|error): ([\w.-]+) /)?.[1]
      ?? line.match(/^\d+:\d+\s+error\s+.*?\s+([@\w/-]+)$/)?.[1]
      ?? (/Missing coverage:/.test(line) ? 'missing-coverage' : /Generated TypeScript API client is out of date/.test(line) ? 'api-drift'
        : /Error: (?:Duplicate|Empty|Missing|Expected one|ENOENT)/.test(line) ? 'inventory' : null);
    if (!code) continue;
    const source = path ? path.filter(Boolean).join(':') : /^\d+:\d+/.test(line) && file ? `${file}:${line.split(':')[0]}` : null;
    const keys = fingerprints('diagnostic', code, line, source, null);
    errors.set(keys.causalSignature, { code, source, step, ...keys });
    if (errors.size === 30) break;
  }
  return [...errors.values()];
}

function artifact(name) {
  const label = name.match(/\((.+)\)$/)?.[1];
  if (/^Back-End-.*-Tests /.test(name)) return `backend-test-output-${label}`;
  if (name.startsWith('Front-End-Integration-Tests ')) return `playwright-results-${label}`;
  if (name.startsWith('Front-End-Unit-Tests ')) return `frontend-test-results-${label}`;
  return null;
}

export function summarize(job, reports, log, attempt) {
  const raw = artifact(job.name);
  const retained = job.run_attempt < attempt && job.conclusion === 'success';
  const report = raw && !retained ? reports.get(raw) : null;
  const step = job.steps?.find(s => s.conclusion === 'failure')?.name;
  const failures = [...(report?.failures ?? [])];
  if (job.conclusion === 'failure' && !failures.length && log) failures.push(...diagnostics(log, step));
  return { id: job.id, name: job.name, url: job.html_url, conclusion: job.conclusion, status: job.status, failedStep: step,
    artifact: raw, evidence: retained ? 'retained' : report ? 'available' : raw && job.conclusion !== 'skipped' ? 'missing' : failures.length ? 'diagnostic'
      : job.conclusion === 'failure' ? 'unavailable' : 'not-applicable', report, failures };
}

function priorRuns(run, current) {
  const history = [];
  const candidates = JSON.parse(api(`workflows/dev-test.yml/runs?event=${run.event}&status=success&per_page=20`)).workflow_runs;
  for (const prior of candidates.filter(row => row.id < run.id && row.run_attempt === 1).slice(0, 10)) {
    const rows = optional(() => list(`runs/${prior.id}/attempts/1/jobs`, 'jobs'));
    if (!rows || workload(rows) !== current.workload) continue;
    const index = optional(() => {
      const item = list(`runs/${prior.id}/artifacts`, 'artifacts').find(a => a.name === 'ci-evidence-1' && !a.expired);
      if (!item) return null;
      const archive = join(env.RUNNER_TEMP, `index-${item.id}.zip`);
      writeFileSync(archive, api(`artifacts/${item.id}/zip`), { flag: 'wx' });
      const data = JSON.parse(execFileSync('unzip', ['-p', archive, 'ci-evidence.json'], { maxBuffer: 4 * 1024 * 1024, timeout: 5000 }));
      if (data.runId !== prior.id || data.attempt !== 1 || data.schemaVersion !== 1) return null;
      return { jobs: data.jobs.map(({ name, conclusion, report }) => ({ name, conclusion, report: { fixtures: report?.fixtures } })) };
    });
    const active = rows.filter(job => job.conclusion !== 'skipped');
    const runnerSeconds = active.length && active.every(job => job.started_at && job.completed_at)
      ? active.reduce((total, job) => total + (Date.parse(job.completed_at) - Date.parse(job.started_at)) / 1000, 0) : null;
    history.push({ id: prior.id, elapsedSeconds: (Date.parse(prior.updated_at) - Date.parse(prior.created_at)) / 1000,
      runnerSeconds, timing: timings(prior, rows), index });
    if (history.length === 5) break;
  }
  return history;
}

export function historyForRun(data, run, timing, headSha, checkoutSha) {
  if (run.run_attempt !== 1 || data?.runId !== run.id || data.attempt !== run.run_attempt
    || data.headSha !== headSha || data.checkoutSha !== checkoutSha || data.workload !== timing.workload) return null;
  return Array.isArray(data.history) ? data.history : null;
}

if (process.argv[1] === fileURLToPath(import.meta.url)) {
  const run = JSON.parse(api(`runs/${env.GITHUB_RUN_ID}/attempts/${env.GITHUB_RUN_ATTEMPT}`));
  const rows = list(`runs/${run.id}/attempts/${run.run_attempt}/jobs`, 'jobs');
  if (process.argv[2] === '--collect-history') {
    const current = { workload: workload(rows) };
    writeFileSync('history.json', JSON.stringify({ runId: run.id, attempt: run.run_attempt, headSha: env.TEST_HEAD_SHA,
      checkoutSha: env.GITHUB_SHA, workload: current.workload, history: optional(() => priorRuns(run, current)) }));
    process.exit(0);
  }
  const reports = new Map();
  const inventory = {};
  let prefetched;
  if (existsSync('evidence')) for (const name of readdirSync('evidence', { recursive: true })) {
    if (!name.endsWith('.json')) continue;
    const data = optional(() => JSON.parse(readFileSync(join('evidence', name), 'utf8')));
    if (!data || String(data.runId) !== String(run.id) || data.attempt !== run.run_attempt || data.checkoutSha !== env.GITHUB_SHA || data.headSha !== env.TEST_HEAD_SHA) continue;
    if (name === `evidence-${run.run_attempt}-history/history.json`) prefetched = data;
    else if (data.suite) inventory[data.suite] = { total: data.total, shards: data.shards };
    else if (data.artifact) reports.set(data.artifact, data);
  }
  const jobs = rows.map(job => summarize(job, reports, job.conclusion === 'failure' ? optional(() => api(`jobs/${job.id}/logs`).toString()) : null, run.run_attempt));
  const timing = timings(run, rows);
  const setups = [...reports.values()].map(item => item.setup).filter(Boolean);
  if (timing) timing.measuredSetups = { samples: setups.length,
    restoreSeconds: setups.reduce((total, item) => total + item.restore, 0), buildSeconds: setups.reduce((total, item) => total + item.build, 0),
    nugetHitRate: setups.length ? setups.filter(item => item.cacheHit).length / setups.length : null };
  let history = null;
  if (timing && run.run_attempt === 1) {
    history = env.HISTORY_PREFETCHED === 'true'
      ? historyForRun(prefetched, run, timing, env.TEST_HEAD_SHA, env.GITHUB_SHA)
      : optional(() => priorRuns(run, timing));
  }
  const indices = history?.map(row => row.index).filter(Boolean) ?? [];
  const recommendations = Object.fromEntries(['browser', 'vitest', 'integration'].map(family =>
    [family, optional(() => recommend({ jobs, inventory }, indices, family))]));
  const missing = jobs.filter(j => ['missing', 'unavailable'].includes(j.evidence));
  const failed = jobs.filter(j => j.conclusion === 'failure');
  for (const [suite, prefix] of [['vitest', 'Front-End-Unit-Tests'], ['browser', 'Front-End-Integration-Tests'], ['integration', 'Back-End-Integration-Tests']]) {
    if (!inventory[suite]) inventory[suite] = { total: null, status: jobs.some(j => j.name.startsWith(prefix) && j.conclusion !== 'skipped') ? 'missing' : 'not-applicable' };
  }
  const result = { schemaVersion: 1, runId: run.id, attempt: run.run_attempt, headSha: env.TEST_HEAD_SHA, checkoutSha: env.GITHUB_SHA,
    status: run.status, jobs, inventory, timing, comparableRuns: history?.map(({ id, elapsedSeconds }) => ({ id, elapsedSeconds })) ?? null,
    budgets: timing && history ? budgets(timing, history) : null,
    comparison: timing && history ? comparison(timing, history.map(row => row.timing)) : null, recommendations };
  writeFileSync('ci-evidence.json', JSON.stringify(result));
  const lines = ['## CI evidence (before reporting finishes)', '', `${failed.length} failed jobs; ${missing.length} missing diagnostic reports.`,
    ...failed.map(job => `- [Job ${job.id}](${job.url}): ${job.failures.length} recorded diagnostics`),
    ...Object.entries(inventory).map(([suite, data]) => `- ${suite}: ${data.status ?? `${data.total} verified once`}`),
    '', `Comparable successful runs: ${history?.length ?? 'unavailable'}. Times in seconds; reporting job excluded.`, ''];
  for (const [key, metric] of Object.entries(result.comparison ?? {})) lines.push(`- ${key}: ${metric.current}; median ${metric.baseline?.median ?? 'n/a'}; delta ${metric.delta ?? 'n/a'}`);
  for (const [family, plan] of Object.entries(recommendations)) if (plan?.rebalance) lines.push(`- Review ${family} partitions: sustained imbalance across ${plan.samples} samples.`);
  if (result.budgets) {
    lines.push('', '### Advisory targets', `Critical path: ${timing.criticalPath.join(' → ')}`, '',
      'Full workflow and runner totals use completed history only. Over budget = three consecutive successful runs above target.', '',
      '| Metric | Current | Target | Samples | Median | p90 | Status |', '|---|---:|---:|---:|---:|---:|---|');
    const fmt = n => Number.isFinite(n) ? Number(n.toFixed(2)) : '—';
    for (const [key, { current, target, baseline, sustained }] of Object.entries(result.budgets)) {
      lines.push(`| ${key} | ${fmt(current)} | ${target} | ${baseline?.n ?? 0} | ${fmt(baseline?.median)} | ${fmt(baseline?.p90)} | ${sustained ? 'Over budget' : '—'} |`);
    }
  }
  appendFileSync(env.GITHUB_STEP_SUMMARY, lines.join('\n') + '\n');
}
