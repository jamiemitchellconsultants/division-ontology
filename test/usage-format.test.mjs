import test from 'node:test';
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import {
  KIT, REASONS, ROLES, STATUSES, USAGE_KINDS, USAGE_SCHEMA_VERSION,
  assembleProjection, notPublished, renderUsage, serializeProjection, validateProjection,
} from '../src/usage-format.mjs';

const NS = 'https://example.test/division#';
const CATALOG = '{"schemaVersion":1}\n';
const A = 'https://a.example/#';
const evidence = (path, startLine, extra = {}) => ({ path, startLine, endLine: startLine, blobId: 'a'.repeat(40), lineCount: 10, role: 'implementation', ...extra });
const node = (name, kind, extra = {}) => ({ iri: A + name, label: name, kind: KIT + kind, denotes: null, designStatus: null, ...extra });
const available = () => ({
  status: 'available', reason: null, leftOut: { inferred: 1, noUsageKind: 2, noCoveredEvidence: 0 },
  nodes: [node('pg', 'dependency'), node('api', 'component'), node('adr1', 'decision', { designStatus: KIT + 'accepted' })],
  records: [
    { type: 'decision', id: A + 'adr1', evidence: [evidence('docs/adr/0001.md', 1, { role: 'selected-document' })] },
    { type: 'assertion', id: A + 'a1', subject: A + 'api', relationship: KIT + 'depends-on', object: A + 'pg', basis: 'direct', evidence: [evidence('src/b.ts', 3), evidence('src/a.ts', 9), evidence('src/a.ts', 2)] },
  ],
});
const entry = (id, usage, extra = {}) => ({ id, origin: 'registered', url: `https://github.com/${id}`, commit: 'c'.repeat(40), stale: false, usage, ...extra });
const projection = (sources) => assembleProjection({ namespace: NS, catalogJson: CATALOG, sources });
const problems = (mutate) => { const value = JSON.parse(serializeProjection(projection([entry('o/a', available())]))); mutate(value); return validateProjection(value); };
const has = (list, text) => assert.ok(list.some((p) => p.includes(text)), `expected "${text}" in ${JSON.stringify(list)}`);

test('constants match ADR 0060', () => {
  assert.equal(USAGE_SCHEMA_VERSION, 1);
  assert.deepEqual(USAGE_KINDS, ['system', 'component', 'dependency', 'deployment-resource', 'decision'].map((k) => KIT + k));
  assert.deepEqual(STATUSES, ['available', 'unavailable', 'invalid', 'not-published']);
  assert.deepEqual(REASONS['not-published'], ['consent-absent', 'consent-invalid']);
  assert.deepEqual(REASONS.unavailable, ['graph-not-enabled', 'graph-absent', 'source-not-readable']);
  assert.deepEqual(REASONS.invalid, ['graph-invalid']);
  assert.deepEqual(ROLES, ['implementation', 'test', 'selected-document', 'ontology', 'deployment']);
});

test('B1: a division with no sources has a valid projection', () => {
  const value = projection([]);
  assert.deepEqual(value.sources, []);
  assert.deepEqual(validateProjection(value), []);
});

test('B19: keys appear in the documented order at every level', () => {
  const value = projection([entry('o/a', available())]);
  assert.deepEqual(Object.keys(value), ['schemaVersion', 'division', 'catalog', 'sources']);
  const [source] = value.sources;
  assert.deepEqual(Object.keys(source), ['id', 'origin', 'url', 'commit', 'stale', 'status', 'reason', 'leftOut', 'nodes', 'records']);
  assert.deepEqual(Object.keys(source.leftOut), ['inferred', 'noUsageKind', 'noCoveredEvidence']);
  assert.deepEqual(Object.keys(source.nodes[0]), ['iri', 'label', 'kind', 'denotes', 'designStatus']);
  const assertion = source.records.find((r) => r.type === 'assertion');
  assert.deepEqual(Object.keys(assertion), ['type', 'id', 'subject', 'relationship', 'object', 'basis', 'evidence']);
  assert.deepEqual(Object.keys(source.records.find((r) => r.type === 'decision')), ['type', 'id', 'evidence']);
  assert.deepEqual(Object.keys(assertion.evidence[0]), ['path', 'startLine', 'endLine', 'blobId', 'lineCount', 'role']);
});

test('B17/Q2: sources, nodes, records and evidence are ordered by code point, whatever the input order', () => {
  const forward = serializeProjection(projection([entry('o/b', notPublished()), entry('o/a', available())]));
  const shuffled = available();
  shuffled.nodes.reverse(); shuffled.records.reverse(); shuffled.records[0].evidence.reverse();
  const backward = serializeProjection(projection([entry('o/a', shuffled), entry('o/b', notPublished())]));
  assert.equal(backward, forward);
  const value = JSON.parse(forward);
  assert.deepEqual(value.sources.map((s) => s.id), ['o/a', 'o/b']);
  assert.deepEqual(value.sources[0].nodes.map((n) => n.iri), [A + 'adr1', A + 'api', A + 'pg']);
  assert.deepEqual(value.sources[0].records.map((r) => r.id), [A + 'a1', A + 'adr1']);
  assert.deepEqual(value.sources[0].records[0].evidence.map((e) => `${e.path}:${e.startLine}`), ['src/a.ts:2', 'src/a.ts:9', 'src/b.ts:3']);
  assert.ok(forward.endsWith('}\n'));
  assert.match(forward, /^\{\n {2}"schemaVersion": 1,/);
});

test('B20: the projection names the division and the SHA-256 of the catalog bytes', () => {
  const value = projection([]);
  assert.equal(value.division.namespace, NS);
  assert.equal(value.catalog.sha256, createHash('sha256').update(CATALOG).digest('hex'));
});

test('B19: the validator refuses unknown fields, missing fields and other versions', () => {
  has(problems((v) => { v.schemaVersion = 2; }), 'schemaVersion must be 1');
  has(problems((v) => { v.extra = true; }), 'projection has unknown field extra');
  has(problems((v) => { delete v.catalog; }), 'projection has no catalog');
  has(problems((v) => { v.sources[0].colour = 'red'; }), 'sources[0] has unknown field colour');
  has(problems((v) => { delete v.sources[0].records[0].evidence[0].lineCount; }), 'has no lineCount');
  has(problems((v) => { v.sources[0].nodes[0].extra = 1; }), 'nodes[0] has unknown field extra');
});

test('the validator checks values, references and order', () => {
  has(problems((v) => { v.catalog.sha256 = 'x'; }), 'catalog.sha256 must be 64 lowercase hex');
  has(problems((v) => { v.sources[0].commit = 'abc'; }), 'commit must be a full commit');
  has(problems((v) => { v.sources[0].origin = 'other'; }), 'origin must be registered or granted');
  has(problems((v) => { v.sources[0].stale = true; }), 'is stale but not granted');
  has(problems((v) => { v.sources[0].status = 'unknown'; }), 'status must be one of');
  has(problems((v) => { v.sources[0].reason = 'graph-absent'; }), 'does not fit status available');
  has(problems((v) => { v.sources[0].records[0].basis = 'inferred'; }), 'basis must be direct');
  has(problems((v) => { v.sources[0].records[0].subject = A + 'missing'; }), 'which is not in nodes');
  has(problems((v) => { v.sources[0].nodes.push({ iri: A + 'zz', label: 'zz', kind: KIT + 'system', denotes: null, designStatus: null }); }), 'which no record names');
  has(problems((v) => { v.sources[0].records[0].evidence[0].endLine = 99; }), 'lineCount must be at least endLine');
  has(problems((v) => { v.sources[0].records[0].evidence[0].role = 'other'; }), 'role must be one of');
  has(problems((v) => { v.sources[0].records[0].evidence[0].blobId = 'xyz'; }), 'blobId must be a git object id');
  has(problems((v) => { v.sources[0].records[0].evidence = []; }), 'evidence must be a non-empty array');
  has(problems((v) => { v.sources[0].records.reverse(); }), 'records is not sorted and unique');
  has(problems((v) => { const [first] = v.sources[0].records[0].evidence; v.sources[0].records[0].evidence.push(first); }), 'evidence is not sorted and unique');
  has(problems((v) => { v.sources[0].records[0] = { type: 'other', id: 'x', evidence: [] }; }), 'type must be assertion or decision');
});

test('status and reason pairs follow ADR 0060', () => {
  assert.deepEqual(validateProjection(projection([entry('o/a', notPublished('consent-invalid'))])), []);
  for (const [status, reason] of [['unavailable', 'graph-absent'], ['invalid', 'graph-invalid'], ['unavailable', 'source-not-readable']]) {
    assert.deepEqual(validateProjection(projection([entry('o/a', { status, reason, leftOut: null, nodes: [], records: [] }, { origin: 'granted' })])), []);
  }
  has(validateProjection(projection([entry('o/a', { ...notPublished(), reason: 'graph-invalid' })])), 'does not fit status not-published');
  has(validateProjection(projection([entry('o/a', { ...available(), status: 'invalid', reason: 'graph-invalid' })])), 'has records but status invalid');
  has(validateProjection(projection([entry('o/a', { ...notPublished(), leftOut: { inferred: 0, noUsageKind: 0, noCoveredEvidence: 0 } })])), 'leftOut must be null unless status is available');
});

test('renderUsage serialises a valid projection and refuses an invalid one', () => {
  const text = renderUsage({ namespace: NS, catalogJson: CATALOG, sources: [entry('o/a', available())] });
  assert.deepEqual(validateProjection(JSON.parse(text)), []);
  assert.throws(() => renderUsage({ namespace: NS, catalogJson: CATALOG, sources: [entry('o/a', { ...available(), reason: 'graph-absent' })] }), /^Error: usage projection is invalid: /);
});
