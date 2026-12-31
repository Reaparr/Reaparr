import { fingerprints } from './test-fingerprint.mjs';
import { appendFileSync, readFileSync, readdirSync, writeFileSync } from 'node:fs';
import { basename, join } from 'node:path';
import { spawnSync } from 'node:child_process';

const secretPatterns = [
  /\b(?:gh[pousr]_[A-Za-z0-9_]{20,}|github_pat_[A-Za-z0-9_]{20,})\b/g,
  /\b(?:Bearer\s+)[A-Za-z0-9._~+\/-]+=*/gi,
  /\b(?:password|passwd|secret|token|api[_-]?key|authorization)\s*[:=]\s*[^\s,;]+/gi,
  /\b[A-Z0-9._%+-]+@[A-Z0-9.-]+\.[A-Z]{2,}\b/gi,
  /https?:\/\/[^\s"'<>]+/gi,
  /(?:[A-Za-z]:)?\/[^\s"'<>:]+(?:\/[^\s"'<>:]*)+/g,
];

function safe(value, limit = 220) {
  let text = String(value ?? '').replace(/[\r\n\t]+/g, ' ').replace(/\x1b\[[0-9;]*m/g, '');
  for (const pattern of secretPatterns) text = text.replace(pattern, '[redacted]');
  return text.replace(/[`*_{}[\]()#+!|<>\\&;@]/g, ' ').replace(/\s+/g, ' ').trim().slice(0, limit);
}

function reportTests(report) {
  return (report.groups ?? []).flatMap(group => (group.tests ?? []).map(test => ({ ...test, className: test.className ?? group.className })));
}

function vitestReport(data) {
  const groups = data.testResults.map(file => {
    const sourceRelativePath = file.name.replace(/^.*\/src\/AppHost\/ClientApp\//, 'src/AppHost/ClientApp/');
    const tests = file.assertionResults.map(test => ({
      id: `${sourceRelativePath}:${test.fullName}`, displayName: test.fullName, status: test.status,
      sourceRelativePath, lineNumber: test.location?.line, durationMs: test.duration,
      exception: { type: 'Vitest', message: test.failureMessages?.[0] },
    }));
    if (file.status === 'failed' && !tests.some(test => test.status === 'failed')) {
      tests.push({ id: sourceRelativePath, displayName: basename(file.name), sourceRelativePath,
        status: 'failed', exception: { type: 'Vitest suite', message: file.message } });
    }
    return { tests, className: sourceRelativePath, durationMs: file.endTime - file.startTime };
  });
  return { groups, summary: { total: data.numTotalTests, passed: data.numPassedTests, failed: data.numFailedTests, skipped: data.numPendingTests } };
}

const failed = test => ['failed', 'error', 'timeout', 'timedout', 'cancelled'].includes(test.status.toLowerCase());

function diagnostic(test, artifact, shard) {
  const stack = String(test.exception?.stackTrace ?? test.exception?.message ?? '').replaceAll('\\', '/');
  const match = stack.match(/\b(tests\/[\w./-]+\.cs):line (\d+)/) ?? stack.match(/\b(src\/[\w./-]+\.(?:cs|ts|vue)):(?:line )?(\d+)/);
  const source = match?.[1] ?? test.sourceRelativePath;
  const line = match ? Number(match[2]) : test.lineNumber ?? null;
  const location = /^(?:tests|src)\/[\w./-]+$/.test(source) ? `${source}${Number.isInteger(line) ? `:${line}` : ''}` : null;
  const identity = test.id ?? `${test.className}.${test.methodName ?? test.displayName}`;
  return {
    identity,
    name: safe(test.displayName ?? test.methodName ?? test.id, 120),
    shard,
    status: test.status,
    ...fingerprints('test', test.exception?.type, test.exception?.message, location, identity),
    exception: safe(test.exception?.type),
    evidence: safe(test.exception?.message?.split(/\r?\n/)[0], 240),
    source: location,
    artifact,
    durationMs: Number.isFinite(test.durationMs) ? Math.round(test.durationMs) : null,
  };
}

function readReports(roots) {
  const reports = [];
  function visit(dir, run) {
    const entries = readdirSync(dir, { withFileTypes: true });
    if (entries.some(file => file.isFile() && file.name === 'test-evidence.json')) {
      run = JSON.parse(readFileSync(join(dir, 'test-evidence.json'), 'utf8'));
    }
    for (const entry of entries) {
      const path = join(dir, entry.name);
      if (entry.isDirectory()) visit(path, run);
      if (!entry.isFile() || !(entry.name.endsWith('.tunit-report.json') || entry.name === 'vitest.json')) continue;
      const data = JSON.parse(readFileSync(path, 'utf8'));
      const report = entry.name === 'vitest.json' ? vitestReport(data) : data;
      if (!report.groups?.some(group => group.tests?.length)) throw new Error(`Empty report: ${path}`);
      const timestamp = Date.parse(run.timestamp ?? report.timestamp);
      reports.push({ report, artifact: run.artifact ?? basename(dir), sha: run.headSha ?? run.commitSha ?? report.commitSha ?? null,
        checkoutSha: run.checkoutSha ?? report.commitSha ?? null,
        timestamp: Number.isFinite(timestamp) ? new Date(timestamp).toISOString() : null });
    }
  }
  for (const root of roots) visit(root, {});
  if (!reports.length) throw new Error('No test reports found');
  return reports;
}

function markdown(title, entries, summary = null) {
  const lines = [`## ${safe(title, 100)}`, ''];
  if (summary) lines.push(`Tests: ${summary.total ?? 0} total; ${summary.passed ?? 0} passed; ${summary.failed ?? 0} failed; ${summary.skipped ?? 0} skipped.`, '');
  if (!entries.length) lines.push('No failed tests were recorded.');
  else {
    lines.push('| Test | Shard | Status | Signature | Evidence | Source | Artifact |', '|---|---|---|---|---|---|---|');
    for (const item of entries.slice(0, 20)) lines.push(`| ${item.name} | ${safe(item.shard, 60)} | ${safe(item.status, 20)} | ${item.signature} | ${item.exception}: ${item.evidence} | ${item.source ?? '—'} | ${safe(item.artifact, 100)} |`);
    if (entries.length > 20) lines.push('', `Showing 20 of ${entries.length} failures. See test-evidence.json for all failures.`);
  }
  return `${lines.join('\n')}\n`;
}

function current(artifact, roots) {
  const reports = readReports(roots);
  const failures = reports.flatMap(({ report }) => reportTests(report).filter(failed).map(test => diagnostic(test, artifact, report.assemblyName ?? 'Vitest')));
  const totals = reports.reduce((all, { report }) => {
    for (const [key, count] of Object.entries(report.summary ?? {})) if (Number.isFinite(count)) all[key] = (all[key] ?? 0) + count;
    return all;
  }, {});
  const fixtures = {};
  for (const { report } of reports) for (const group of report.groups) {
    if (!group.className) continue;
    const duration = Number.isFinite(group.durationMs) ? group.durationMs : group.tests.reduce((sum, test) => sum + (test.durationMs ?? 0), 0);
    fixtures[group.className] = (fixtures[group.className] ?? 0) + Math.round(duration);
  }
  const attachments = roots.filter(root => artifact.startsWith('playwright-results-')).flatMap(root =>
    readdirSync(root, { recursive: true }).filter(file => /(?:^|\/)(?:failure\.png|trace\.zip)$/.test(file)));
  const result = { artifact, headSha: process.env.TEST_HEAD_SHA ?? null, checkoutSha: process.env.GITHUB_SHA ?? reports[0].checkoutSha,
    runId: process.env.GITHUB_RUN_ID, attempt: Number(process.env.GITHUB_RUN_ATTEMPT) || null,
    timestamp: new Date().toISOString(), reports: reports.length, summary: totals, fixtures, attachments,
    setup: process.env.CI_RESTORE_SECONDS ? { restore: Number(process.env.CI_RESTORE_SECONDS), build: Number(process.env.CI_BUILD_SECONDS),
      cacheHit: process.env.CI_NUGET_HIT === 'true' } : null,
    distinctFailures: new Set(failures.map(item => item.causalSignature)).size, failures };
  writeFileSync(join(roots[0], 'test-evidence.json'), `${JSON.stringify(result, null, 2)}\n`);
  if (process.env.GITHUB_STEP_SUMMARY) appendFileSync(process.env.GITHUB_STEP_SUMMARY, markdown(artifact, failures, totals));
}

function history(roots) {
  const reports = readReports(roots).sort((a, b) => (a.timestamp ?? '').localeCompare(b.timestamp ?? ''));
  const tests = new Map();
  const diffCache = new Map();
  for (const { report, artifact, sha, checkoutSha, timestamp } of reports) {
    for (const test of reportTests(report)) {
      const identity = test.id ?? `${test.className}.${test.methodName ?? test.displayName}`;
      const row = tests.get(identity) ?? { identity, name: safe(test.displayName ?? test.methodName ?? identity, 120), executions: [], durations: [], failures: [] };
      const status = String(test.status ?? 'unknown').toLowerCase();
      const execution = { artifact, shard: report.assemblyName ?? 'Vitest', sha, checkoutSha, timestamp, status,
        durationMs: Number.isFinite(test.durationMs) ? Math.round(test.durationMs) : null };
      row.source = test.sourceRelativePath ?? row.source;
      row.executions.push(execution);
      if (execution.durationMs != null) row.durations.push(execution.durationMs);
      if (failed(test)) row.failures.push({ ...diagnostic(test, artifact, execution.shard), timestamp, sha, checkoutSha });
      tests.set(identity, row);
    }
  }
  const result = [...tests.values()].filter(row => row.failures.length).map(row => {
    const recovered = row.failures.some(f => f.sha && f.timestamp && row.executions.some(e =>
      e.sha === f.sha && e.timestamp > f.timestamp && e.status === 'passed'));
    const durations = row.durations.sort((a, b) => a - b);
    let sourceChanged = row.source && row.executions.length > 1 ? false : null;
    for (let i = 1; row.source && i < row.executions.length; i++) {
      const before = row.executions[i - 1].checkoutSha, after = row.executions[i].checkoutSha;
      if (![before, after].every(sha => /^[a-f0-9]{40}$/i.test(sha))) {
        sourceChanged = null;
        continue;
      }
      if (before === after) continue;
      const key = `${before}..${after}`;
      if (!diffCache.has(key)) {
        const diff = spawnSync('git', ['diff', '--name-only', '-z', key, '--', 'tests', 'src'], { encoding: 'utf8', timeout: 3000 });
        diffCache.set(key, diff.status === 0 ? new Set(diff.stdout.split('\0')) : null);
      }
      const files = diffCache.get(key);
      if (!files) sourceChanged = null;
      else if (files.has(row.source)) {
        sourceChanged = true;
        break;
      }
    }
    return { identity: row.identity, name: row.name, executions: row.executions.length,
      failureRate: row.failures.length / row.executions.length,
      distinctSignatures: [...new Set(row.failures.map(f => f.signature))],
      distinctCauses: [...new Set(row.failures.map(f => f.causalSignature))],
      sameCheckoutRecovery: row.failures.some(f => f.checkoutSha && f.timestamp && row.executions.some(e =>
        e.checkoutSha === f.checkoutSha && e.timestamp > f.timestamp && e.status === 'passed')),
      durationMs: durations.length ? { min: durations[0], median: (durations[Math.floor((durations.length - 1) / 2)] + durations[Math.floor(durations.length / 2)]) / 2, max: durations.at(-1) } : null,
      firstFailure: row.failures[0].timestamp, lastFailure: row.failures.at(-1).timestamp,
      sameShaRecovery: recovered, sourceChanged, failures: row.failures };
  });
  const output = { reports: reports.length, tests: result };
  process.stdout.write(`${JSON.stringify(output, null, 2)}\n`);
}

const args = process.argv.slice(2);
if (args[0] === '--history') history(args.slice(1));
else if (args.length >= 2) current(args[0], args.slice(1));
else {
  console.error('Usage: node .github/scripts/test-evidence.mjs <artifact-name> <result-root>... | --history <artifact-root>...');
  process.exitCode = 2;
}
