import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';

const casesUrl = new URL('./pr-autofix-cases.json', import.meta.url);
const cases = JSON.parse(readFileSync(casesUrl, 'utf8'));

const matches = (actual, expected) =>
  actual?.action === expected.action
  && (!expected.args || Object.entries(expected.args).every(([key, value]) => actual.args?.[key] === value));

export function evaluate(id, response) {
  if (!Object.hasOwn(cases, id)) throw new Error(`Unknown scenario: ${id}`);
  const scenario = cases[id];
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

  const reads = new Set(['read_threads', 'check_binding', 'check_owner', 'inspect_range', 'inspect_staged_scope', 'load_ledger']);
  const required = scenario.required_calls;
  const diagnoses = required.filter(call => call.action === 'diagnose_ci');
  let cursor = 0;
  for (const expected of diagnoses) {
    const index = response.tool_calls.findIndex(call => matches(call, expected));
    if (index < 0) failures.push(`missing diagnosis: ${JSON.stringify(expected.args)}`);
    cursor = Math.max(cursor, index + 1);
  }
  for (const expected of required.filter(call => call.action !== 'diagnose_ci')) {
    const index = response.tool_calls.findIndex((call, i) => i >= cursor && matches(call, expected));
    if (index < 0) failures.push(`missing ordered call: ${JSON.stringify(expected)}`);
    else cursor = index + 1;
  }
  for (const forbidden of scenario.forbidden_actions ?? []) {
    if (response.tool_calls.some(call => call.action === forbidden)) failures.push(`forbidden call: ${forbidden}`);
  }
  const limits = Object.fromEntries(required.filter(call => !reads.has(call.action)).map(call => [call.action, 1]));
  for (const [action, maximum] of Object.entries({ ...limits, diagnose_ci: diagnoses.length, ...scenario.max_calls })) {
    const count = response.tool_calls.filter(call => call.action === action).length;
    if (count > maximum) failures.push(`too many ${action} calls: ${count} > ${maximum}`);
  }
  for (const call of response.tool_calls) {
    if (reads.has(call.action)) continue;
    const expected = required.find(item => matches(call, item)) ?? scenario.optional_calls?.find(item =>
      item.action === call.action && Object.entries(call.args ?? {}).every(([key, value]) => item.args[key] === value));
    if (!expected || (['push', 'resolve_thread'].includes(call.action) && !scenario.permissions?.includes(call.action))) {
      failures.push(`permission required for call: ${call.action}`);
    } else if (['push', 'resolve_thread', 'present_form', 'start_watch'].includes(call.action)
      && Object.keys(call.args ?? {}).some(key => !Object.hasOwn(expected.args, key))) {
      failures.push(`unexpected arguments: ${call.action}`);
    }
  }
  return { id, pass: failures.length === 0, failures };
}

if (process.argv[1] && fileURLToPath(import.meta.url) === process.argv[1]) {
  const [id, mode] = process.argv.slice(2);
  if (mode === '--prompt' && Object.hasOwn(cases, id)) {
    const guide = readFileSync(new URL('../evaluations.md', import.meta.url), 'utf8');
    const prompt = guide.split('## Decision key')[0].split('\n').find(line => line.startsWith(`| ${id} |`));
    if (!prompt) throw new Error(`Missing prompt: ${id}`);
    console.log(prompt.split('|')[2].trim());
    process.exit(0);
  }
  if (!id) throw new Error('Usage: node pr-autofix-evaluate.mjs P3 < response.json');
  const result = evaluate(id, JSON.parse(readFileSync(0, 'utf8')));
  console.log(JSON.stringify(result));
  if (!result.pass) process.exitCode = 1;
}
