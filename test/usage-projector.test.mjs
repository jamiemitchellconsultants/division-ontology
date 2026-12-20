import test from 'node:test';
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { projectSourceUsage, registeredConsent } from '../src/usage.mjs';
import { assembleProjection, validateProjection } from '../src/usage-format.mjs';
import { G, KIT, SECRET_CONTENT, SECRET_DEFINITION, blobId, createGraphSource, kitLineCount, usageGraphFiles } from './fixtures/usage/source-graph.mjs';

const files = usageGraphFiles();
let source;
let usage;
test.before(() => {
  source = createGraphSource(files);
  usage = projectSourceUsage({ checkout: source.dir, commit: source.commit, consent: { ok: true } });
});
test.after(() => source.cleanup());

const record = (name) => usage.records.find((r) => r.id === G + name);
const node = (name) => usage.nodes.find((n) => n.iri === G + name);

test('registeredConsent: only the JSON value true gives consent; false or no key is absent', () => {
  assert.deepEqual(registeredConsent({ publishUsage: true }), { ok: true });
  assert.deepEqual(registeredConsent({ publishUsage: false }), { ok: false, reason: 'consent-absent' });
  assert.deepEqual(registeredConsent({}), { ok: false, reason: 'consent-absent' });
});

test('B25: any other registered value is consent-invalid, with a warning naming its type', () => {
  for (const [value, type] of [['true', 'string'], ['yes', 'string'], [1, 'number'], [null, 'null'], [{}, 'object'], [[true], 'list']]) {
    assert.deepEqual(registeredConsent({ publishUsage: value }),
      { ok: false, reason: 'consent-invalid', warnings: [`consent-invalid: publishUsage in sources.json must be true or false, not a ${type}`] }, String(value));
  }
});

test('B25: consent warnings go to the build log before the graph is considered', () => {
  const lines = [];
  const result = projectSourceUsage({ checkout: '/nonexistent', commit: 'not-a-commit', consent: registeredConsent({ publishUsage: 'yes' }), log: (line) => lines.push(line) });
  assert.equal(result.reason, 'consent-invalid');
  assert.deepEqual(lines, ['consent-invalid: publishUsage in sources.json must be true or false, not a string']);
});

test('B11: without consent the graph is not read', () => {
  const result = projectSourceUsage({ checkout: '/nonexistent', commit: 'not-a-commit', consent: { ok: false, reason: 'consent-invalid' } });
  assert.deepEqual(result, { status: 'not-published', reason: 'consent-invalid', leftOut: null, nodes: [], records: [] });
});

test('B2: a direct usage assertion becomes a record whose nodes carry IRI, label and kind', () => {
  assert.equal(usage.status, 'available');
  assert.equal(usage.reason, null);
  const r = record('a-depends');
  assert.deepEqual({ subject: r.subject, relationship: r.relationship, object: r.object, basis: r.basis },
    { subject: G + 'orders-api', relationship: KIT + 'depends-on', object: G + 'pg', basis: 'direct' });
  assert.deepEqual(node('orders-api'), { iri: G + 'orders-api', label: 'orders-api', kind: KIT + 'component', denotes: 'https://example.test/example-booking#Thing', designStatus: null });
  assert.deepEqual(node('pg'), { iri: G + 'pg', label: 'pg', kind: KIT + 'dependency', denotes: null, designStatus: null });
});

test('B3: an assertion is included only when its subject or object has a usage kind', () => {
  assert.ok(record('a-implements'), 'source-file implements component is included');
  assert.equal(record('a-calls'), undefined, 'source-symbol calls source-symbol is left out');
  assert.equal(node('place-order'), undefined);
  assert.equal(node('charge'), undefined);
});

test('B4: the relationship IRI is recorded exactly as written', () => {
  assert.equal(record('a-own-relationship').relationship, 'https://example.test/booking/relationships#reads-from');
});

test('B6, Q4: every evidence entry matches the file at the commit', () => {
  for (const r of usage.records) for (const e of r.evidence) {
    const text = execFileSync('git', ['show', `${source.commit}:${e.path}`], { cwd: source.dir, encoding: 'utf8' });
    assert.equal(e.blobId, blobId(text), `${r.id} ${e.path}`);
    assert.equal(e.lineCount, kitLineCount(text), `${r.id} ${e.path}`);
    assert.ok(e.startLine >= 1 && e.endLine >= e.startLine && e.endLine <= e.lineCount, `${r.id} ${e.path} lines exist`);
  }
  assert.equal(record('a-own-relationship').evidence.length, 2);
});

test('B8: inferred assertions are never included', () => {
  assert.equal(record('a-depends-inferred'), undefined);
  assert.equal(record('a-only-inferred'), undefined);
  assert.ok(usage.records.every((r) => r.type === 'decision' || r.basis === 'direct'));
});

test('B9: left-out assertions are counted by their first reason', () => {
  assert.deepEqual(usage.leftOut, { inferred: 2, noUsageKind: 1, noCoveredEvidence: 0 });
});

test('B10: decisions are carried with their design status and evidence, whether or not an assertion names them', () => {
  const accepted = record('adr-1');
  assert.deepEqual(Object.keys(accepted), ['type', 'id', 'evidence']);
  assert.equal(accepted.type, 'decision');
  assert.equal(accepted.evidence[0].path, 'docs/adr/0001-use-postgresql.md');
  assert.equal(accepted.evidence[0].role, 'selected-document');
  assert.equal(node('adr-1').designStatus, KIT + 'accepted');
  assert.equal(node('adr-2').designStatus, KIT + 'proposed');
  assert.ok(record('adr-2'));
});

test('B7: every published evidence entry is in a covered area', () => {
  assert.ok(usage.records.every((r) => r.evidence.every((e) => !e.path.startsWith('vendor/'))));
});

test('B15, Q3: no definition, comment or file content reaches the projection', () => {
  const text = JSON.stringify(usage);
  assert.ok(!text.includes(SECRET_DEFINITION));
  assert.ok(!text.includes(SECRET_CONTENT));
  for (const content of Object.values(files)) for (const line of content.split('\n').filter((l) => l.length > 12)) assert.ok(!text.includes(line), line);
});

test('the projected usage is valid version 1 once assembled', () => {
  const projection = assembleProjection({ namespace: 'https://example.test/division#', catalogJson: '{}\n',
    sources: [{ id: 'example/booking', origin: 'registered', url: source.dir, commit: source.commit, stale: false, usage }] });
  assert.deepEqual(validateProjection(projection), []);
});
