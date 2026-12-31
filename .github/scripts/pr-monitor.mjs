import { existsSync, mkdirSync, readFileSync, realpathSync, renameSync, writeFileSync } from 'node:fs';
import { dirname, isAbsolute, relative, resolve, sep } from 'node:path';
import { fileURLToPath } from 'node:url';
import { createHash, randomUUID } from 'node:crypto';
import { spawnSync } from 'node:child_process';

const args = process.argv.slice(2);
const value = key => { const i = args.indexOf(key); return i < 0 ? null : args[i + 1]; };
const has = key => args.includes(key);
const repo = value('--repo');
const pr = Number(value('--pr'));
const statePath = value('--state');
const once = has('--once') || !has('--watch');
const interval = Number(value('--interval') ?? 20);
const duration = Number(value('--duration') ?? 300);
const sessionsPath = value('--sessions');

function fail(message) { console.error(message); process.exit(2); }
function outsideCheckout(path) {
  const absolute = resolve(path);
  let existing = absolute;
  while (!existsSync(existing)) existing = dirname(existing);
  const actual = realpathSync(existing);
  const rel = relative(fileURLToPath(new URL('../../', import.meta.url)), actual);
  return isAbsolute(path) && (rel === '..' || rel.startsWith(`..${sep}`) || isAbsolute(rel));
}
let deadline, calls = 0;
function gh(argv) {
  const timeout = Math.min(30000, deadline - Date.now());
  if (timeout <= 0) throw new Error('Watch deadline reached');
  calls++;
  const result = spawnSync('gh', argv, { encoding: 'utf8', maxBuffer: 32 * 1024 * 1024, timeout });
  if (result.error || result.status !== 0) throw new Error(`GitHub read failed (${result.error?.code ?? result.status})`);
  return result.stdout;
}
function safeWrite(path, data) {
  mkdirSync(dirname(path), { recursive: true, mode: 0o700 });
  const temp = `${path}.${randomUUID()}.tmp`;
  writeFileSync(temp, `${JSON.stringify(data)}\n`, { mode: 0o600, flag: 'wx' });
  renameSync(temp, path);
}
const query = `query($owner:String!,$name:String!,$pr:Int!,$endCursor:String){
  repository(owner:$owner,name:$name){pullRequest(number:$pr){
    number state headRefOid headRefName baseRefOid baseRefName mergeable headRepository{nameWithOwner}
    reviewThreads(first:100,after:$endCursor){pageInfo{hasNextPage endCursor}
      nodes{id isResolved isOutdated comments(first:1){nodes{databaseId author{login} body path line originalLine}}}}
  }}}`;

export function observe(previous, read = gh, session = sessionsPath) {
  const { repo, pr } = previous;
  const [owner, name] = repo.split('/');
  const pages = (...args) => JSON.parse(read(['api', '--paginate', '--slurp', ...args]));
  const reviews = pages('graphql', '-f', `owner=${owner}`, '-f', `name=${name}`, '-F', `pr=${pr}`, '-f', `query=${query}`)
    .map(page => page.data.repository.pullRequest);
  const { reviewThreads: firstPage, ...binding } = reviews[0];
  if (!firstPage?.nodes) throw new Error('Review thread data unavailable');
  const sha = binding.headRefOid;
  if (reviews.some(page => page.number !== pr || page.headRefOid !== sha || page.baseRefOid !== binding.baseRefOid)) throw new Error('PR changed during pagination');
  const threads = reviews.flatMap(page => page.reviewThreads.nodes).flatMap(thread => {
    const root = thread.comments.nodes[0];
    if (!['coderabbitai', 'coderabbitai[bot]', 'coderabbit[bot]'].includes(root?.author?.login)) return [];
    return [{ id: thread.id, resolved: thread.isResolved, outdated: thread.isOutdated, rootId: root.databaseId,
      author: root.author.login, path: root.path, line: root.line ?? root.originalLine,
      digest: createHash('sha256').update(root.body).digest('hex') }];
  });
  const api = (path, key) => pages(`repos/${repo}/${path}per_page=100`).flatMap(page => page[key]);
  const headRepo = binding.headRepository?.nameWithOwner;
  const candidate = api(`actions/workflows/dev-test.yml/runs?head_sha=${sha}&event=pull_request&`, 'workflow_runs')
    .find(r => r.head_sha === sha && r.head_branch === binding.headRefName && (r.pull_requests.length
      ? r.pull_requests.some(p => p.number === pr)
      : headRepo && headRepo.toLowerCase() !== repo.toLowerCase() && r.head_repository?.full_name === headRepo));
  const run = candidate ? { id: candidate.id, attempt: candidate.run_attempt, status: candidate.status, conclusion: candidate.conclusion,
    elapsedSeconds: candidate.status === 'completed' ? (Date.parse(candidate.updated_at) - Date.parse(candidate.run_attempt > 1 ? candidate.run_started_at : candidate.created_at)) / 1000 : null } : null;
  const sameHead = previous.binding?.headRefOid === sha;
  const sameRun = sameHead && run && previous.run?.id === run.id;
  const jobs = [];
  if (run) {
    const rows = api(`actions/runs/${run.id}/attempts/${run.attempt}/jobs?`, 'jobs');
    for (const { id, name, status, conclusion, html_url, completed_at } of rows) jobs.push({ id, name, status, conclusion, html_url, completed_at, attempt: run.attempt });
    if (sameRun) for (const old of previous.jobs) {
      if (old.attempt < run.attempt && old.conclusion === 'success' && !jobs.some(j => j.name === old.name)) jobs.push(old);
    }
  }
  const bot = api(`commits/${sha}/check-runs?`, 'check_runs').find(c => c.name === 'CodeRabbit' && c.head_sha === sha);
  const check = bot ? { id: bot.id, status: bot.status, conclusion: bot.conclusion, title: bot.output?.title?.slice(0, 100) } : null;
  const state = { repo, pr, binding, run, jobs, check, threads };
  if (session) {
    state.cycle = createHash('sha256').update(resolve(session)).digest('hex');
    const times = failedAt(jobs);
    if (sameRun && previous.cycle === state.cycle && previous.failureTimes) times.push(...previous.failureTimes);
    if (times.length) {
      times.sort();
      state.failureTimes = [times[0], times.at(-1)];
    }
  }
  const events = [];
  for (const type of ['binding', 'run', 'check']) {
    if (JSON.stringify(previous[type]) !== JSON.stringify(state[type])) events.push({ type, data: state[type] });
  }
  for (const job of jobs) if (job.status === 'completed' && !['success', 'skipped'].includes(job.conclusion)
    && !(sameRun && previous.jobs.some(old => old.id === job.id && old.conclusion === job.conclusion))) {
    events.push({ type: 'job_failed', runId: run.id, data: job });
  }
  const oldThreads = new Map(previous.threads?.map(t => [t.id, JSON.stringify(t)]));
  for (const thread of threads) if (oldThreads.get(thread.id) !== JSON.stringify(thread)) events.push({ type: 'thread', data: thread });
  const changed = previous.binding && (!sameHead || binding.baseRefOid !== previous.binding.baseRefOid);
  const stop = changed ? 'binding-changed' : binding.state !== 'OPEN' ? 'closed' : run?.status === 'completed' && check?.status === 'completed' ? 'settled' : null;
  return { state, events, stop };
}

function failedAt(jobs) {
  return jobs.filter(job => job.conclusion === 'failure' && job.completed_at).map(job => job.completed_at);
}

export function efficiency(file, jobs, failureTimes = failedAt(jobs)) {
  if (!file) return { status: 'not-requested' };
  if (!existsSync(file)) return { status: 'unavailable', reason: 'session-record path does not exist' };
  let records;
  try {
    records = readFileSync(file, 'utf8').trim().split('\n').filter(Boolean).map(JSON.parse);
    if (!records.every(r => r && typeof r === 'object' && !Array.isArray(r))) throw new Error('invalid record');
  } catch { return { status: 'unavailable', reason: 'session records are not valid JSON Lines' }; }
  if (!records.length) return { status: 'no-telemetry', reason: 'no session records' };
  const count = key => {
    const values = records.map(record => record[key]).filter(value => Number.isFinite(value) && value >= 0);
    return values.length ? values.reduce((a, b) => a + b, 0) : null;
  };
  const times = values => values.map(value => Date.parse(value)).filter(Number.isFinite).sort((a, b) => a - b);
  const failed = times([...failureTimes, ...records.map(r => r.failedAt)]);
  const elapsed = (key, start) => {
    const end = times(records.map(r => r[key])).find(time => time >= start);
    return end == null ? null : end - start;
  };
  const signatures = records.map(r => r.failureSignatures).filter(Array.isArray);
  return { status: 'available', diagnosisMs: elapsed('firstDiagnosisAt', failed[0]), repairMs: elapsed('repairCompletedAt', failed[0]),
    pushMs: elapsed('pushedAt', failed.at(-1)), calls: count('calls'), repeatedReads: count('repeatedReads'),
    compactions: count('compactions'), repeatedApprovals: count('repeatedApprovals'), pushesToGreen: count('pushesToGreen'),
    distinctFailures: signatures.length ? new Set(signatures.flat()).size : null, waitMs: count('waitMs'), investigationMs: count('investigationMs') };
}

async function main() {
  if (!/^[\w.-]+\/[\w.-]+$/.test(repo) || !Number.isSafeInteger(pr) || pr < 1 || !statePath) fail('Usage: --repo OWNER/REPO --pr N --state /private/path [--once|--watch --interval 20 --duration 300] [--sessions /private/session.jsonl]');
  if (!outsideCheckout(statePath) || !outsideCheckout(dirname(statePath))
    || (sessionsPath && (!outsideCheckout(sessionsPath) || resolve(sessionsPath) === resolve(statePath)))) fail('Use distinct absolute paths outside the checkout');
  if (![interval, duration].every(n => Number.isSafeInteger(n) && n > 0 && n <= 86400)) fail('Invalid interval or duration');
  let state = existsSync(statePath) ? JSON.parse(readFileSync(statePath, 'utf8')) : { repo, pr };
  if (state.repo !== repo || state.pr !== pr) fail('Private state is bound to another repository or PR');
  deadline = Date.now() + duration * 1000;
  let reason = 'deadline';
  do {
    let observation;
    try {
      observation = observe(state);
    } catch (error) {
      reason = Date.now() >= deadline ? 'deadline' : 'read-failure';
      console.error(error instanceof SyntaxError ? 'Malformed GitHub response' : error.message);
      process.exitCode = 2;
      break;
    }
    state = observation.state;
    if (sessionsPath) state.efficiency = { ...efficiency(sessionsPath, state.jobs, state.failureTimes), monitorReads: calls };
    safeWrite(statePath, state);
    for (const event of observation.events) console.log(JSON.stringify(event));
    if (once || observation.stop) { reason = observation.stop ?? 'once'; break; }
    if (Date.now() + interval * 1000 >= deadline) break;
    await new Promise(resolve => setTimeout(resolve, interval * 1000));
  } while (Date.now() < deadline);
  console.log(JSON.stringify({ type: 'snapshot', reason, repo, pr, run: state.run, check: state.check,
    unresolved: state.threads?.filter(t => !t.resolved).length ?? null, efficiency: state.efficiency }));
}
if (process.argv[1] === fileURLToPath(import.meta.url)) main().catch(error => fail(error instanceof SyntaxError ? 'Malformed private state or GitHub response' : error.message));
