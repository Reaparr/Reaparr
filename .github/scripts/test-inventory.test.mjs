import assert from 'node:assert/strict';
import { test } from 'node:test';
import { verify } from './test-inventory.mjs';

const cases = ['A', 'B', 'New.Case(1)', 'New.Case(2)'];
const shards = [['first', ['B']], ['second', ['New.Case(1)', 'New.Case(2)']], ['last', ['A']]];

test('requires every discovered variant exactly once regardless of order', () => {
  assert.equal(verify(cases, shards), 4);
  assert.throws(() => verify(cases, shards.slice(1)), /Missing 1 tests: .*B/);
  assert.throws(() => verify(cases, [...shards, ['extra', ['A']]]), /Duplicate or unexpected test in extra/);
  assert.throws(() => verify(cases, [...shards, ['extra', ['X']]]), /unexpected test in extra/);
  assert.throws(() => verify(cases, [...shards, ['unused', []]]), /Empty shard: unused/);
  assert.throws(() => verify([...cases, 'B'], shards), /duplicate discovery/);
  assert.throws(() => verify([], []), /Empty/);
});
