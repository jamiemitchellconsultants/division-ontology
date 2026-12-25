import test from 'node:test';
import assert from 'node:assert/strict';
import { withPilotFixture } from './fixtures/c4/fixture-repos.mjs';
import { loadSnapshot } from '../src/c4/snapshot.mjs';
import { buildImpactInput, impactInputBytes } from '../src/c4/impact-input.mjs';

const DIV = 'https://example.test/division#';
const ALPHA_NS = 'https://alpha.example/#';
const keysOf = (input, id) => Object.keys(input.sources.find((s) => s.id === id));

async function withDeclarations(f, { registered, granted }) {
  f.writeDivision('division.json', JSON.stringify({ namespace: DIV, stewards: ['steward-one'] }));
  const manifest = JSON.parse(f.readDivision('sources.json'));
  manifest.sources = manifest.sources.filter((s) => s.id !== 'fixture/Beta')
    .map((s) => (s.id === 'fixture/Alpha' && registered !== undefined ? { ...s, relationshipNames: registered } : s));
  f.writeDivision('sources.json', JSON.stringify(manifest));
  const catalog = JSON.parse(f.readDivision('dist/catalog.json'));
  catalog.sources = catalog.sources.map((s) => (s.id === 'fixture/Beta' ? { ...s, origin: 'granted' } : s));
  f.writeDivision('dist/catalog.json', JSON.stringify(catalog));
  if (granted !== undefined) {
    f.writeSource('fixture/Beta', '.division-relationships.json', granted);
    const commit = f.commitSource('fixture/Beta', 'declare');
    catalog.sources = catalog.sources.map((s) => (s.id === 'fixture/Beta' ? { ...s, commit } : s));
    f.writeDivision('dist/catalog.json', JSON.stringify(catalog));
  }
  return f.publishDivision('declarations');
}

test('without declarations the impact input bytes are unchanged', () => withPilotFixture((f) => {
  const before = impactInputBytes(buildImpactInput({ snapshot: loadSnapshot(f), registry: null }));
  f.writeDivision('division.json', JSON.stringify({ namespace: DIV, stewards: ['steward-one'] }));
  const catalogCommit = f.commitDivision('division only');
  const after = impactInputBytes(buildImpactInput({ snapshot: loadSnapshot({ ...f, catalogCommit }), registry: null }));
  assert.equal(after.toString().replace(/"catalogCommit":"[0-9a-f]+","catalogSha256":"[0-9a-f]+"/, ''), before.toString().replace(/"catalogCommit":"[0-9a-f]+","catalogSha256":"[0-9a-f]+"/, ''));
}));

test('a registered and a granted declaration reach the impact input in order (B6)', () => withPilotFixture(async (f) => {
  const catalogCommit = await withDeclarations(f, {
    registered: [{ division: DIV, namespace: ALPHA_NS }],
    granted: JSON.stringify({ schemaVersion: 1, relationshipNames: [{ division: DIV, namespace: 'https://beta.example/#' }] }) });
  const input = buildImpactInput({ snapshot: loadSnapshot({ ...f, catalogCommit }), registry: null });
  assert.equal(input.sources.find((s) => s.id === 'fixture/Alpha').relationshipNamespace, ALPHA_NS);
  assert.equal(input.sources.find((s) => s.id === 'fixture/Beta').relationshipNamespace, 'https://beta.example/#');
  assert.deepEqual(keysOf(input, 'fixture/Alpha').filter((k) => ['commit', 'relationshipNamespace', 'graph'].includes(k)), ['commit', 'relationshipNamespace', 'graph']);
}));

test('an invalid granted file marks the source, and another division is ignored', () => withPilotFixture(async (f) => {
  const catalogCommit = await withDeclarations(f, { registered: [{ division: 'https://other.test/#', namespace: ALPHA_NS }], granted: '{ not json' });
  const input = buildImpactInput({ snapshot: loadSnapshot({ ...f, catalogCommit }), registry: null });
  assert.equal(input.sources.find((s) => s.id === 'fixture/Beta').relationshipDeclaration, 'invalid');
  assert.ok(!('relationshipNamespace' in input.sources.find((s) => s.id === 'fixture/Alpha')));
  assert.ok(!('relationshipDeclaration' in input.sources.find((s) => s.id === 'fixture/Alpha')));
}));

test('an invalid registered declaration that reached main is marked, not fatal', () => withPilotFixture(async (f) => {
  const catalogCommit = await withDeclarations(f, { registered: [{ division: DIV, namespace: DIV }] });
  const input = buildImpactInput({ snapshot: loadSnapshot({ ...f, catalogCommit }), registry: null });
  assert.equal(input.sources.find((s) => s.id === 'fixture/Alpha').relationshipDeclaration, 'invalid');
}));
