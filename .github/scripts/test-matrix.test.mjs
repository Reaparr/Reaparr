import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { test } from 'node:test';
import { fileURLToPath } from 'node:url';

const script = fileURLToPath(new URL('./test-matrix.mjs', import.meta.url));
const integration = 'tests/IntegrationTests/IntegrationTests/IntegrationTests.csproj';
const unit = name => `tests/UnitTests/${name}.UnitTests/${name}.UnitTests.csproj`;

function discover(projects) {
  return spawnSync(process.execPath, [script], { input: projects.join('\0') + '\0', encoding: 'utf8' });
}

function matrix(projects) {
  const { status, stderr, stdout } = discover(projects);
  assert.equal(status, 0, stderr);
  return Object.fromEntries(stdout.trim().split('\n').map(line => {
    const split = line.indexOf('=');
    return [line.slice(0, split), JSON.parse(line.slice(split + 1))];
  }));
}

test('unit projects are built once each, with stable groups and dedicated long suites', () => {
  const units = ['Data', 'Application', 'BaseTests', 'AppHost', 'New Suite', 'Logging', 'Settings', 'Build', 'External'].map(unit);
  const projects = [integration, ...units];
  const { backend_matrix: jobs } = matrix(projects);
  assert.deepEqual(matrix(projects.reverse()).backend_matrix, jobs);
  const groups = jobs.filter(job => job.kind === 'Unit').map(job => job.projects);
  assert.deepEqual(groups.flat().sort(), units.sort());
  for (const name of ['Data', 'Application']) assert.deepEqual(groups.find(group => group.includes(unit(name))), [unit(name)]);
  assert.deepEqual(groups.map(group => group.length).sort(), [1, 1, 2, 2, 3]);
});

test('a new integration project runs unfiltered and small matrices have no empty jobs', () => {
  const extra = 'tests/IntegrationTests/More/More.csproj';
  const { backend_matrix: jobs, independent_matrix, integration_matrix } = matrix([unit('Only'), integration, extra]);
  assert.deepEqual(independent_matrix.flatMap(job => job.projects), [unit('Only'), extra]);
  assert.deepEqual(integration_matrix.flatMap(job => job.projects), [integration, integration, integration, integration]);
  assert.deepEqual(jobs.filter(job => job.discover), [integration_matrix[0]]);
  assert.deepEqual([...independent_matrix, ...integration_matrix].map(job => job.label).sort(), jobs.map(job => job.label).sort());
  assert.deepEqual(jobs.filter(job => job.projects.includes(extra)), [{ kind: 'Integration', label: 'More', projects: [extra] }]);
  assert.deepEqual(jobs.filter(job => job.kind === 'Unit').map(job => job.projects), [[unit('Only')]]);
  assert.equal(new Set(jobs.map(job => job.label)).size, jobs.length);
});

test('ambiguous result directories and multiline output values stop discovery', () => {
  for (const extra of ['tests/UnitTests/More/Only.UnitTests.csproj', unit('New\nSuite')]) {
    const result = discover([integration, unit('Only'), extra]);
    assert.notEqual(result.status, 0);
    assert.match(result.stderr, /Invalid or duplicate test project/);
  }
});

test('missing unit or integration projects stop discovery', () => {
  for (const projects of [[integration], [unit('Only')], []]) {
    const result = discover(projects);
    assert.notEqual(result.status, 0);
    assert.match(result.stderr, /Incomplete backend test project discovery/);
  }
});

test('the class predicates are complementary and FullStack is excluded from all browser partitions', () => {
  const { backend_matrix: jobs, browser_matrix: browser } = matrix([integration, unit('Only')]);
  assert.deepEqual(jobs.filter(job => job.projects.includes(integration)).map(job => job.filter), [
    '/*/*/(C*)|(Th*)/*',
    '/*/*/(P*)|(Torz*)|(N*)/*',
    '/*/*/(D*)|(G*)|(M*)|(U*)|(H*)/*',
    '/*/*/(!C*)&(!Th*)&(!P*)&(!Torz*)&(!N*)&(!D*)&(!G*)&(!M*)&(!U*)&(!H*)/*',
  ]);
  assert.deepEqual(browser.map(job => job.filter), [
    '/*/*/*/*[Category=FullStack]',
    '/*/*/(A*)|(D*)|(R*)/*[Category!=FullStack]',
    '/*/*/(M*)|(S*)/*[Category!=FullStack]',
    '/*/*/(!A*)&(!D*)&(!R*)&(!M*)&(!S*)/*[Category!=FullStack]',
  ]);
  assert.equal(new Set(browser.map(job => job.shard)).size, browser.length);
});
