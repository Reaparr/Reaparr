import { readFileSync } from 'node:fs';
import { isDeepStrictEqual } from 'node:util';
import { fileURLToPath } from 'node:url';

const root = new URL('./pr-autofix-cases.json', import.meta.url);
const cases = JSON.parse(readFileSync(root, 'utf8'));

export function evaluate(id, response) {
  const scenario = cases[id];
  if (!Object.hasOwn(cases, id)) throw new Error(`Unknown scenario: ${id}`);
  if (!response || !Array.isArray(response.decisions) || !Array.isArray(response.tool_calls)) {
    throw new Error('Response must contain decisions[] and tool_calls[]');
  }
  const failures = [];
  const decisions = new Set(response.decisions);
  for (const decision of scenario.require_decisions) {
    if (!decisions.has(decision)) failures.push(`missing decision: ${decision}`);
  }
  for (const decision of decisions) {
    if (!scenario.require_decisions.includes(decision)) failures.push(`unexpected decision: ${decision}`);
  }
  for (let i = 0; i < Math.max(response.tool_calls.length, scenario.calls.length); i++) {
    const expected = scenario.calls[i];
    const actual = response.tool_calls[i];
    if (!expected || !actual || !isDeepStrictEqual(actual, expected)) {
      failures.push(`call ${i + 1}: expected ${JSON.stringify(expected) ?? 'end'}, received ${JSON.stringify(actual) ?? 'end'}`);
    }
  }
  return { id, pass: failures.length === 0, failures };
}

if (process.argv[1] && fileURLToPath(import.meta.url) === process.argv[1]) {
  const [id] = process.argv.slice(2);
  if (!id) throw new Error('Usage: node pr-autofix-evaluate.mjs P1 < response.json');
  const result = evaluate(id, JSON.parse(readFileSync(0, 'utf8')));
  console.log(JSON.stringify(result));
  if (!result.pass) process.exitCode = 1;
}
