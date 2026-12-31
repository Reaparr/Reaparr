import assert from 'node:assert/strict';
import { mkdtemp, mkdir, readFile, writeFile, rm as removeFixture } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { test } from 'node:test';
import { checkSkillIntegrity } from './skill-integrity-check.mjs';

async function fixture(t, { skills = {}, docs = {}, workflow = 'node --test .skillshare/evaluations/*.test.mjs' } = {}) {
  const root = await mkdtemp(path.join(tmpdir(), 'skill-integrity-'));
  t.after(() => removeFixture(root, { recursive: true, force: true }));
  await mkdir(path.join(root, '.skillshare/skills'), { recursive: true });
  await mkdir(path.join(root, '.skillshare/evaluations'), { recursive: true });
  await mkdir(path.join(root, '.github/workflows'), { recursive: true });
  for (const [folder, content] of Object.entries(skills)) {
    await mkdir(path.join(root, '.skillshare/skills', folder), { recursive: true });
    await writeFile(path.join(root, '.skillshare/skills', folder, 'SKILL.md'), `---\nname: ${content.name ?? folder}\ndescription: ${content.description ?? 'Test skill.'}\n---\nBody.\n`);
  }
  await writeFile(path.join(root, '.skillshare/evaluations.md'), docs.evaluations ?? 'Evaluation guide.\nRun `node --test .skillshare/evaluations/*.test.mjs`.\n');
  await writeFile(path.join(root, 'AGENTS.md'), docs.agents ?? 'Agent guide.\n');
  await writeFile(path.join(root, '.github/workflows/check.yml'), `steps:\n  - run: ${workflow}\n`);
  return root;
}

test('accepts healthy references and reports overlapping semantic ownership as nonblocking', async t => {
  const root = await fixture(t, {
    skills: { 'reaparr-example': { description: 'Use for example task ownership.' }, 'reaparr-other': { description: 'Use for example task ownership.' } },
    docs: { evaluations: 'Use `example` skill.\nRun `node --test .skillshare/evaluations/*.test.mjs`.\n' },
  });
  const result = await checkSkillIntegrity(root);
  assert.equal(result.pass, true);
  assert.ok(result.warnings.length > 0);
});

test('client examples and a package-provided runner resolve without installed dependencies', async t => {
  const root = await fixture(t, { skills: { 'reaparr-frontend': {} } });
  const client = path.join(root, 'src/AppHost/ClientApp');
  await mkdir(path.join(client, 'tests'), { recursive: true });
  await writeFile(path.join(client, 'tests/setup.ts'), '');
  await writeFile(path.join(client, 'package.json'), JSON.stringify({ scripts: { test: 'other' }, devDependencies: { vitest: '4' }, dependencies: { typescript: '6', vue: '3' } }));
  await writeFile(path.join(client, 'bun.lock'), `{"packages": {
    "vitest": ["vitest@4", "", {"bin":{"vitest":"vitest.mjs"}}],
    "typescript": ["typescript@6", "", {"bin":{"tsc":"bin/tsc"}}],
    "vue": ["vue@3", "", {}],
    "indirect": ["indirect@1", "", {"bin":{"transitive":"bin.js"}}],
  }}`);
  const examples = path.join(root, '.skillshare/skills/reaparr-frontend/examples.md');
  await writeFile(examples, '`tests/setup.ts`, `bun run vitest list` and `bun run tsc`');
  assert.deepEqual((await checkSkillIntegrity(root)).errors, []);
  await writeFile(examples, '`bun run vue` and `bun run transitive`');
  assert.deepEqual((await checkSkillIntegrity(root)).errors, ['vue', 'transitive'].map(command =>
    `.skillshare/skills/reaparr-frontend/examples.md: unknown package command 'bun run ${command}'`));
});

test('rejects broken references and missing harness paths', async t => {
  const root = await fixture(t, { docs: { agents: '[missing](.skillshare/nope.md) and `.skillshare/missing.json`\n' } });
  const result = await checkSkillIntegrity(root);
  assert.equal(result.pass, false);
  assert.ok(result.errors.some(error => error.includes("broken reference '.skillshare/nope.md'")));
  assert.ok(result.errors.some(error => error.includes("missing harness path '.skillshare/missing.json'")));
});

test('quoted names resolve the same folder and skill references as plain names', async t => {
  const root = await fixture(t, {
    skills: { 'reaparr-example': { name: '"reaparr-example" # owner' }, 'reaparr-other': { name: "'reaparr-other'" } },
    docs: { agents: 'Use `reaparr-example` and `reaparr-other`.' },
  });
  assert.deepEqual((await checkSkillIntegrity(root)).errors, []);
});
test('rejects renamed skill directories and duplicate names', async t => {
  const root = await fixture(t, { skills: { 'reaparr-first': {}, 'reaparr-second': {} } });
  const second = path.join(root, '.skillshare/skills/reaparr-second/SKILL.md');
  await writeFile(second, (await readFile(second, 'utf8')).replace('name: reaparr-second', 'name: reaparr-first'));
  const result = await checkSkillIntegrity(root);
  assert.equal(result.pass, false);
  assert.ok(result.errors.some(error => error.includes('does not match skill folder')));
  assert.ok(result.errors.some(error => error.includes("duplicate skill name 'reaparr-first'")));
});

test('description validation requires content inside quotes and indented blocks', async t => {
  const root = await fixture(t, { skills: {
    'reaparr-empty': { description: '""' }, 'reaparr-spaces': { description: "'   '" },
    'reaparr-folded': { description: '>\n  \nmetadata:\n  triggers: []' }, 'reaparr-literal': { description: '|-' },
    'reaparr-valid': { description: '>-\n  Nonempty\n  description.' },
  } });
  const { errors } = await checkSkillIntegrity(root);
  assert.deepEqual(errors.map(error => path.basename(path.dirname(error))).sort(),
    ['reaparr-empty', 'reaparr-folded', 'reaparr-literal', 'reaparr-spaces']);
});
test('rejects skills without valid frontmatter names or descriptions', async t => {
  const root = await fixture(t, { skills: { 'reaparr-example': {} } });
  const file = path.join(root, '.skillshare/skills/reaparr-example/SKILL.md');
  await writeFile(file, '# Missing metadata\n');
  const result = await checkSkillIntegrity(root);
  assert.equal(result.pass, false);
  assert.ok(result.errors.some(error => error.includes('missing valid frontmatter name')));
});

test('the harness must run in a step, not appear in comments, labels or echoed text', async t => {
  const root = await fixture(t);
  const command = 'node --test .skillshare/evaluations/*.test.mjs';
  const workflow = path.join(root, '.github/workflows/check.yml');
  await writeFile(workflow, `steps:\n  # - run: ${command}\n  - name: ${command}\n    run: |\n      # ${command}\n      echo ${command}\n`);
  assert.deepEqual((await checkSkillIntegrity(root)).errors, [`workflow command not found: ${command}`]);
  await writeFile(workflow, `steps:\n  -   name: Harness\n      run: |\n          ${command} other.test.mjs\n`);
  assert.deepEqual((await checkSkillIntegrity(root)).errors, []);
  await writeFile(workflow, `jobs:\n  check:\n    steps:\n    - run: ${command}\n`);
  assert.deepEqual((await checkSkillIntegrity(root)).errors, []);
  await writeFile(workflow, `jobs:\n  check:\n    steps:\n    - run: echo skipped\n    env:\n      run: ${command}\n`);
  assert.deepEqual((await checkSkillIntegrity(root)).errors, [`workflow command not found: ${command}`]);
});
test('rejects missing evaluation skills and absent workflow or harness commands', async t => {
  const root = await fixture(t, { docs: { evaluations: '## Decision key\n| P1 | `unknown-skill`: example |\n`node --test .skillshare/evaluations/*.test.mjs`\n`bun run removed`' }, workflow: 'echo not checked' });
  const result = await checkSkillIntegrity(root);
  assert.equal(result.pass, false);
  assert.ok(result.errors.some(error => error.includes("references missing skill 'unknown-skill'")));
  assert.ok(result.errors.some(error => error.includes('workflow command not found')));
  assert.ok(result.errors.some(error => error.includes('unknown package command')));
});
