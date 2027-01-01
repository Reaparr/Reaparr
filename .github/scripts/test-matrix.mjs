import { readFileSync } from 'node:fs';
import { basename } from 'node:path';

const projects = readFileSync(0, 'utf8').split('\0').filter(Boolean).sort();
const backend = [];
const small = [];
const integration = [];
const names = new Set();

for (const project of projects) {
  const name = basename(project, '.csproj');
  if (/[\r\n]/.test(project) || !name || names.has(name)) throw new Error(`Invalid or duplicate test project: ${JSON.stringify(project)}`);
  names.add(name);
  if (project.startsWith('tests/IntegrationTests/')) {
    integration.push(project);
  } else if (name === 'Application.UnitTests' || name === 'Data.UnitTests') {
    backend.push({ kind: 'Unit', label: name, projects: [project] });
  } else {
    small.push(project);
  }
}

// Stripe the shorter suites across three runners, sharing a build within each group.
for (let i = 0; i < Math.min(3, small.length); i++) {
  backend.push({ kind: 'Unit', label: `group-${i + 1}`, projects: small.filter((_, j) => j % 3 === i) });
}
if (!backend.length || !integration.length) throw new Error('Incomplete backend test project discovery');

function classPartitions(groups) {
  return [
    ...groups.map(prefixes => ({ label: prefixes.join('').toLowerCase(), predicate: prefixes.map(prefix => `(${prefix}*)`).join('|') })),
    { label: 'other', predicate: groups.flat().map(prefix => `(!${prefix}*)`).join('&') },
  ];
}

for (const project of integration) {
  const name = basename(project, '.csproj');
  const suite = { kind: 'Integration', projects: [project] };
  if (name === 'IntegrationTests') {
    for (const { label, predicate } of classPartitions([['C', 'Th'], ['P', 'Torz', 'N'], [...'DGMUH']])) {
      backend.push({ ...suite, label: `${name}-${label}`, filter: `/*/*/${predicate}/*` });
    }
  } else {
    backend.push({ ...suite, label: name });
  }
}

const browser = [
  { shard: 'full-stack', filter: '/*/*/*/*[Category=FullStack]' },
  ...classPartitions([[...'ADR'], [...'MS']]).map(({ label, predicate }) => ({
    shard: `browser-${label}`, filter: `/*/*/${predicate}/*[Category!=FullStack]`,
  })),
];

const shared = backend.filter(job => job.filter);
if (!shared.length) throw new Error('Missing shared IntegrationTests project');
shared[0].discover = true;
console.log(`independent_matrix=${JSON.stringify(backend.filter(job => !job.filter))}`);
console.log(`integration_matrix=${JSON.stringify(shared)}`);
console.log(`backend_matrix=${JSON.stringify(backend)}`);
console.log(`browser_matrix=${JSON.stringify(browser)}`);
