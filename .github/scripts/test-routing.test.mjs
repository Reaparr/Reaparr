import assert from 'node:assert/strict';
import { test } from 'node:test';
import { route } from './test-routing.mjs';

const active = (...paths) => Object.entries(route(paths.map(filename => ({ filename })))).filter(([, value]) => value).map(([name]) => name);
for (const [path, expected] of [
  ['.skillshare/evaluations/case.json', ['agents']], ['.agents/skills/x', ['agents']], ['AGENTS.md', ['agents']],
  ['.coderabbit.yml', ['coderabbit']], ['docs/guide.md', []], ['.github/scripts/pr-monitor.mjs', ['agents']],
  ['src/AppHost/ClientApp/.editorconfig', ['frontend']], ['src/Application/Handler.cs', ['backend']],
  ['tests/EndToEndTests/Fixture.cs', ['backend']], ['.github/scripts/test-matrix.mjs', ['backend']],
  ['src/Library.Contracts/Model.cs', ['frontend', 'backend']], ['src/Api/ItemDTO.cs', ['frontend', 'backend']],
  ['Directory.Build.props', ['frontend', 'backend']], ['.github/scripts/test-evidence.mjs', ['frontend', 'backend']],
  ['.github/actions/new-shared/action.yml', ['github', 'agents', 'frontend', 'backend']],
  ['.github/workflows/dev-test.yml', ['github', 'agents', 'frontend', 'backend']],
]) test(`route ${path}`, () => assert.deepEqual(active(path), expected));

test('changes accumulate across paths and both sides of renames', () => {
  const client = 'src/AppHost/ClientApp/test.ts';
  assert.deepEqual(active(client, 'tests/A.cs', 'AGENTS.md'), ['agents', 'frontend', 'backend']);
  assert.equal(route([{ filename: client, previous_filename: 'tools/A.cs' }]).backend, true);
  assert.equal(route([{ filename: 'tests/OldFixture.cs', status: 'removed' }]).agents, true);
});

test('dispatch and truncated file inventories never narrow the run', () => {
  for (const options of [{ manual: true }, { expected: 3001 }]) {
    assert.ok(Object.values(route([{ filename: 'docs/info.md' }], options)).every(Boolean));
  }
});
