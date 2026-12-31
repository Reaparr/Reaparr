import { readFileSync, readdirSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';

export function verify(discovered, shards) {
  const missing = new Set(discovered);
  if (!missing.size || missing.size !== discovered.length || !shards.length) throw new Error('Empty or duplicate discovery');
  for (const [label, ids] of shards) {
    if (!ids.length) throw new Error(`Empty shard: ${label}`);
    for (const id of ids) {
      if (typeof id !== 'string' || !id || !missing.delete(id)) {
        throw new Error(`Duplicate or unexpected test in ${label}: ${JSON.stringify(id)}`);
      }
    }
  }
  if (missing.size) throw new Error(`Missing ${missing.size} tests: ${JSON.stringify([...missing].slice(0, 10))}`);
  return discovered.length;
}

const read = path => JSON.parse(readFileSync(path, 'utf8'));
const clientFile = name => name.replace(/^.*\/src\/AppHost\/ClientApp\//, '');

if (process.argv[1] === fileURLToPath(import.meta.url)) {
  const [suite, root, matrix] = process.argv.slice(2);
  let dirs;
  if (suite === 'vitest') dirs = [1, 2].map(n => join(root, `frontend-test-results-${n}`));
  else if (suite === 'browser') dirs = JSON.parse(matrix).map(job => join(root, `playwright-results-${job.shard}`, 'TestResults'));
  else if (suite === 'integration') dirs = JSON.parse(matrix).filter(job => job.filter).map(job => join(root, `backend-test-output-${job.label}`, 'IntegrationTests'));
  else throw new Error(`Unknown suite: ${suite}`);

  const inventory = read(join(dirs[0], 'discovery.json'));
  const expected = suite === 'vitest' ? inventory.map(test => clientFile(test.file)) : inventory.tests.map(test => test.uid);
  const shards = dirs.map(dir => {
    if (suite === 'vitest') return [dir, read(join(dir, 'vitest.json')).testResults.map(file => clientFile(file.name))];
    const reports = readdirSync(dir).filter(name => name.endsWith('.tunit-report.json'));
    if (reports.length !== 1) throw new Error(`Expected one TUnit report in ${dir}, found ${reports.length}`);
    return [dir, read(join(dir, reports[0])).groups.flatMap(group => group.tests.map(test => test.id))];
  });
  const total = verify(expected, shards);
  if (process.env.GITHUB_ACTIONS) writeFileSync(`inventory-${suite}.json`, JSON.stringify({
    suite, total, shards: shards.map(([, ids]) => ids.length), runId: process.env.GITHUB_RUN_ID,
    attempt: Number(process.env.GITHUB_RUN_ATTEMPT), headSha: process.env.TEST_HEAD_SHA, checkoutSha: process.env.GITHUB_SHA,
  }));
  console.log(`${suite}: ${total} ${suite === 'vitest' ? 'files' : 'cases'} exactly once across ${shards.length} shards (${shards.map(([, ids]) => ids.length).join(', ')})`);
}
