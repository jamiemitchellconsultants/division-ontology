import test from 'node:test';
import assert from 'node:assert/strict';
import { mkdirSync, rmSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { createFixtureDivision } from './fixtures/onboarding/fixture-division.mjs';
import { KIT, usageGraphFiles } from './fixtures/usage/source-graph.mjs';
import { GRANTED_CONSENT_PATH, carryStaleUsage, readPublishedUsage } from '../src/usage.mjs';
import { validateProjection } from '../src/usage-format.mjs';

const ID = 'example/granted';
const quiet = { log: () => {} };
const consented = { ...usageGraphFiles(), [GRANTED_CONSENT_PATH]: '{"schemaVersion":1,"publishUsage":true}\n' };
const entryOf = (division, id = ID) => JSON.parse(division.dist('usage.json')).sources.find((s) => s.id === id);
const withoutStale = ({ stale, ...rest }) => rest;

async function publishedDivision() {
  const division = createFixtureDivision();
  division.addSource(ID);
  division.commitSource(ID, consented);
  division.grant(ID);
  await division.run('build', quiet);
  return division;
}

test('carryStaleUsage copies the previous entry only when its commit matches', () => {
  const usage = { status: 'available', reason: null, leftOut: { inferred: 0, noUsageKind: 0, noCoveredEvidence: 0 }, nodes: [], records: [] };
  const previous = new Map([[ID, { id: ID, commit: 'a'.repeat(40), stale: false, ...usage }]]);
  assert.deepEqual(carryStaleUsage(previous, ID, 'a'.repeat(40)), usage);
  const unreadable = { status: 'unavailable', reason: 'source-not-readable', leftOut: null, nodes: [], records: [] };
  assert.deepEqual(carryStaleUsage(previous, ID, 'b'.repeat(40)), unreadable);
  assert.deepEqual(carryStaleUsage(new Map(), ID, 'a'.repeat(40)), unreadable);
});

test('readPublishedUsage treats a missing, unreadable or other-version projection as empty', () => {
  const division = createFixtureDivision();
  try {
    const path = join(division.root, 'dist', 'usage.json');
    assert.equal(readPublishedUsage(division.root).size, 0);
    mkdirSync(join(division.root, 'dist'), { recursive: true });
    for (const text of ['{ broken', '{"schemaVersion":2,"sources":[]}', '{"schemaVersion":1}']) {
      writeFileSync(path, text);
      assert.equal(readPublishedUsage(division.root).size, 0, text);
    }
    writeFileSync(path, JSON.stringify({ schemaVersion: 1, sources: [{ id: ID, commit: 'a'.repeat(40) }] }));
    assert.equal(readPublishedUsage(division.root).get(ID).commit, 'a'.repeat(40));
  } finally { division.cleanup(); }
});

test('B22: a granted source whose access was removed is carried stale with its records unchanged', async () => {
  const division = await publishedDivision();
  try {
    const before = entryOf(division);
    division.revoke(ID);
    await division.run('build', quiet);
    const after = entryOf(division);
    assert.equal(after.stale, true);
    assert.deepEqual(withoutStale(after), withoutStale(before));
    await division.run('check', quiet);
  } finally { division.cleanup(); }
});

test('B22: a granted source whose import fails is carried at its published commit', async () => {
  const division = await publishedDivision();
  try {
    const before = entryOf(division);
    division.commitSource(ID, { '.division-ontology.json': '{ broken' });
    await division.run('build', quiet);
    const after = entryOf(division);
    assert.equal(after.stale, true);
    assert.equal(after.commit, before.commit);
    assert.deepEqual(after.records, before.records);
  } finally { division.cleanup(); }
});

test('B22: without a previous entry for the carried commit the source is unavailable and not readable', async () => {
  const division = await publishedDivision();
  try {
    rmSync(join(division.root, 'dist', 'usage.json'));
    division.revoke(ID);
    await division.run('build', quiet);
    const after = entryOf(division);
    assert.deepEqual({ stale: after.stale, status: after.status, reason: after.reason, records: after.records },
      { stale: true, status: 'unavailable', reason: 'source-not-readable', records: [] });
  } finally { division.cleanup(); }
});

test('B23: every status is distinguishable in one projection', async () => {
  const division = await publishedDivision();
  try {
    const emptyGraph = {
      'ontology.config.json': JSON.stringify({ sourceGraph: { enabled: true, root: 'graph', evidence: {} } }),
      'graph/graph.ttl': `@prefix kit: <${KIT}> . <urn:g:manifest> a kit:SourceKnowledgeGraph ; kit:schemaVersion 2 .\n`,
    };
    const registered = {
      'example/not-published': [{}, usageGraphFiles()],
      'example/not-enabled': [{ publishUsage: true }, { 'ontology.config.json': '{"sourceGraph":{"enabled":false}}' }],
      'example/invalid': [{ publishUsage: true }, { ...usageGraphFiles(), 'graph/graph.ttl': '@prefix : <x> . this is not turtle' }],
      'example/no-records': [{ publishUsage: true }, emptyGraph],
    };
    for (const [id, [extra, files]] of Object.entries(registered)) {
      division.addSource(id);
      division.commitSource(id, files);
      division.register(id, extra);
    }
    division.revoke(ID);
    await division.run('build', quiet);
    const projection = JSON.parse(division.dist('usage.json'));
    assert.deepEqual(validateProjection(projection), []);
    const summary = Object.fromEntries(projection.sources.map((s) => [s.id, [s.status, s.reason, s.stale, s.records.length > 0]]));
    assert.deepEqual(summary, {
      'example/granted': ['available', null, true, true],
      'example/invalid': ['invalid', 'graph-invalid', false, false],
      'example/no-records': ['available', null, false, false],
      'example/not-enabled': ['unavailable', 'graph-not-enabled', false, false],
      'example/not-published': ['not-published', 'consent-absent', false, false],
    });
  } finally { division.cleanup(); }
});
