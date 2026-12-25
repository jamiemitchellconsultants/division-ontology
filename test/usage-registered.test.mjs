import test from 'node:test';
import assert from 'node:assert/strict';
import { createFixtureDivision } from './fixtures/onboarding/fixture-division.mjs';
import { usageGraphFiles } from './fixtures/usage/source-graph.mjs';
import { validateProjection } from '../src/usage-format.mjs';
import { evaluateMergePolicy } from '../src/merge-policy.mjs';

const ID = 'example/booking';

async function build({ extra, files = usageGraphFiles() }) {
  const division = createFixtureDivision();
  division.addSource(ID);
  division.commitSource(ID, files);
  division.register(ID, extra);
  const lines = [];
  await division.run('build', { log: (line) => lines.push(line) });
  const usage = JSON.parse(division.dist('usage.json'));
  return { division, usage, entry: usage.sources[0], lines };
}

test('B11: a registered source without publishUsage is not published, whatever its graph holds', async () => {
  const { division, entry, lines } = await build({ extra: {}, files: { ...usageGraphFiles(), 'graph/graph.ttl': '@prefix : <x> . this is not turtle' } });
  try {
    assert.deepEqual({ status: entry.status, reason: entry.reason, records: entry.records }, { status: 'not-published', reason: 'consent-absent', records: [] });
    assert.ok(lines.every((line) => line.startsWith(`${ID}: graph-invalid: `)), 'the graph is read for collection only');
  } finally { division.cleanup(); }
});

test('B2, B12: publishUsage true publishes the source graph usage', async () => {
  const { division, usage, entry } = await build({ extra: { publishUsage: true } });
  try {
    assert.deepEqual(validateProjection(usage), []);
    assert.equal(entry.status, 'available');
    assert.equal(entry.records.length, 5);
    assert.equal(entry.commit, division.catalog().sources[0].commit);
  } finally { division.cleanup(); }
});

test('ADR 0061: any value other than true means not published, and the build still succeeds', async () => {
  for (const value of ['yes', 'true', 1, false, null]) {
    const { division, entry } = await build({ extra: { publishUsage: value } });
    try { assert.equal(entry.status, 'not-published', String(value)); } finally { division.cleanup(); }
  }
});

test('B25: an unclear registered value is listed consent-invalid and the build log names the source', async () => {
  const { division, entry, lines } = await build({ extra: { publishUsage: 'yes' } });
  try {
    assert.deepEqual({ status: entry.status, reason: entry.reason }, { status: 'not-published', reason: 'consent-invalid' });
    assert.deepEqual(lines, [`${ID}: consent-invalid: publishUsage in sources.json must be true or false, not a string`]);
  } finally { division.cleanup(); }
});

test('B16: an invalid graph does not fail the build; the source is listed invalid and the catalog is published', async () => {
  const { division, entry, lines } = await build({ extra: { publishUsage: true }, files: { ...usageGraphFiles(), 'graph/graph.ttl': '@prefix : <x> . this is not turtle' } });
  try {
    assert.deepEqual({ status: entry.status, reason: entry.reason, leftOut: entry.leftOut, records: entry.records },
      { status: 'invalid', reason: 'graph-invalid', leftOut: null, records: [] });
    assert.equal(division.catalog().sources[0].id, ID);
    assert.equal(lines.length, 1);
    assert.match(lines[0], new RegExp(`^${ID}: graph-invalid: `));
  } finally { division.cleanup(); }
});

test('B12: a consent change to sources.json needs a current steward approval', () => {
  const decision = evaluateMergePolicy({ changedPaths: ['sources.json'], classification: { mode: 'review', reasons: [] }, reviews: [], headSha: 'a'.repeat(40), stewardLogins: ['steward-one'] });
  assert.equal(decision.allowed, false);
});

test('B17: the same registered inputs give the same bytes', async () => {
  const { division } = await build({ extra: { publishUsage: true } });
  try {
    const first = division.dist('usage.json');
    await division.run('build', { log: () => {} });
    assert.equal(division.dist('usage.json'), first);
    await division.run('check', { log: () => {} });
  } finally { division.cleanup(); }
});
