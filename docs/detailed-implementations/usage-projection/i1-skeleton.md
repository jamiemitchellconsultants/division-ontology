# I1. Walking skeleton: detailed implementation plan

**Inputs:**
- [Behaviours](../../features/usage-projection/02-behaviours.md). Delivered here: B1, B5, B17, B18, B19, B20, B21 and B24. Quality attributes respected: Q2, Q5 and Q6.
- [Architecture](../../features/usage-projection/03-architecture.md). ADRs [0060](../../adr/0060-publish-usage-as-a-closed-versioned-dist-usage-json.md) and [0063](../../adr/0063-treat-dist-usage-json-as-a-generated-catalog-file.md).
- [Task overview](../../superpowers/plans/usage-projection/plan.md): read its Global constraints first.

**Branch:** `feature/usage-projection/dev-build`. **Start:** the plan pull request is merged.

**Every task:**
1. Write the test file shown, and run it with `node --test <file>` to see it fail.
2. Write the code, and run `npm test` to see everything pass. Where `dotnet` is not installed, run `node --test test/*.test.mjs` instead; only the C4 and impact tests that need the .NET engine may fail, and they fail the same way on `main`.
3. Review the staged diff with `git diff --cached` and `git diff --cached --check`.
4. Commit with the message given, then push.

Never stage `dist/`. A `diff` block shows the change to an existing file: apply the lines marked `+` and `-` where the unchanged lines around them show.

What is deployable at the end: every build writes and checks a valid `dist/usage.json` that lists each source as `not-published`, and the scheduled sync proposes and merges it with the catalog.

---

## Task 1: Projection format, ordering and validation (B1, B17, B19, B20, Q2, Q6)

`src/usage-format.mjs` is pure: no file or git access. It holds the constants of ADR 0060, builds the projection in its key and sort order, validates a parsed projection against the closed version 1 format, and serialises it. `renderUsage` refuses to serialise an invalid projection, because that is a builder bug.

### 1.1 `test/usage-format.test.mjs`

```js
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
```

### 1.2 `src/usage-format.mjs`

```js
// Usage projection format, version 1 (feature #441, ADR 0060). Pure functions: no file or git access.
import { createHash } from 'node:crypto';

/** The projection's file name under dist/. */
export const USAGE_FILE = 'usage.json';
/** The only format version this module writes and accepts. */
export const USAGE_SCHEMA_VERSION = 1;
/** The Ontology Kit schema namespace used for kinds, relationships and design statuses. */
export const KIT = 'https://ontology-kit.dev/schema#';
/** Node kinds that make an assertion usage evidence (U1). */
export const USAGE_KINDS = Object.freeze(['system', 'component', 'dependency', 'deployment-resource', 'decision'].map((kind) => KIT + kind));
/** Every SourceUsageStatus. */
export const STATUSES = Object.freeze(['available', 'unavailable', 'invalid', 'not-published']);
/** The reason codes each status may carry; available carries none. */
export const REASONS = Object.freeze({
  available: Object.freeze([]),
  unavailable: Object.freeze(['graph-not-enabled', 'graph-absent', 'source-not-readable']),
  invalid: Object.freeze(['graph-invalid']),
  'not-published': Object.freeze(['consent-absent', 'consent-invalid']),
});
/** Evidence roles, as the C4 graph loader normalises them. */
export const ROLES = Object.freeze(['implementation', 'test', 'selected-document', 'ontology', 'deployment']);

const byCodepoint = (a, b) => (a < b ? -1 : a > b ? 1 : 0);
const COMMIT = /^[0-9a-f]{40}$/;
const SHA256 = /^[0-9a-f]{64}$/;
const BLOB = /^(?:[0-9a-f]{40}|[0-9a-f]{64})$/;
const LEFT_OUT_KEYS = ['inferred', 'noUsageKind', 'noCoveredEvidence'];

/**
 * The usage of a source whose usage is not published.
 * @param {'consent-absent'|'consent-invalid'} reason Why it is not published.
 * @returns {object} A Usage with no records.
 */
export function notPublished(reason = 'consent-absent') {
  return { status: 'not-published', reason, leftOut: null, nodes: [], records: [] };
}

function evidenceKey(e) { return [e.path, String(e.startLine).padStart(12, '0'), String(e.endLine).padStart(12, '0'), e.role]; }
function compareEvidence(a, b) {
  const left = evidenceKey(a), right = evidenceKey(b);
  for (let i = 0; i < left.length; i++) { const c = byCodepoint(left[i], right[i]); if (c) return c; }
  return 0;
}

function orderedEvidence(e) {
  return { path: e.path, startLine: e.startLine, endLine: e.endLine, blobId: e.blobId, lineCount: e.lineCount, role: e.role };
}

function orderedRecord(r) {
  const evidence = r.evidence.map(orderedEvidence).sort(compareEvidence);
  if (r.type === 'decision') return { type: 'decision', id: r.id, evidence };
  return { type: 'assertion', id: r.id, subject: r.subject, relationship: r.relationship, object: r.object, basis: r.basis, evidence };
}

function orderedNode(n) {
  return { iri: n.iri, label: n.label, kind: n.kind, denotes: n.denotes ?? null, designStatus: n.designStatus ?? null };
}

function orderedSource({ id, origin, url, commit, stale, usage }) {
  return {
    id, origin, url, commit, stale,
    status: usage.status,
    reason: usage.reason,
    leftOut: usage.leftOut === null ? null : { inferred: usage.leftOut.inferred, noUsageKind: usage.leftOut.noUsageKind, noCoveredEvidence: usage.leftOut.noCoveredEvidence },
    nodes: usage.nodes.map(orderedNode).sort((a, b) => byCodepoint(a.iri, b.iri)),
    records: usage.records.map(orderedRecord).sort((a, b) => byCodepoint(a.id, b.id)),
  };
}

/**
 * Builds the projection object in ADR 0060's key and sort order.
 * @param {{namespace: string, catalogJson: string, sources: object[]}} input The division namespace,
 *   the exact dist/catalog.json text this build wrote, and one UsageEntry per source.
 * @returns {object} The projection.
 */
export function assembleProjection({ namespace, catalogJson, sources }) {
  return {
    schemaVersion: USAGE_SCHEMA_VERSION,
    division: { namespace },
    catalog: { sha256: createHash('sha256').update(catalogJson, 'utf8').digest('hex') },
    sources: sources.map(orderedSource).sort((a, b) => byCodepoint(a.id, b.id)),
  };
}

/**
 * Serialises a projection exactly as dist/usage.json is written.
 * @param {object} projection An assembled projection.
 * @returns {string} Two-space JSON with a final newline.
 */
export function serializeProjection(projection) {
  return `${JSON.stringify(projection, null, 2)}\n`;
}

const isObject = (value) => value !== null && typeof value === 'object' && !Array.isArray(value);
const isText = (value) => typeof value === 'string' && value.length > 0;
const isCount = (value) => Number.isSafeInteger(value) && value >= 0;
const isLine = (value) => Number.isSafeInteger(value) && value >= 1;

function exactKeys(value, keys, where, problems) {
  if (!isObject(value)) { problems.push(`${where} must be an object`); return false; }
  for (const key of Object.keys(value)) if (!keys.includes(key)) problems.push(`${where} has unknown field ${key}`);
  for (const key of keys) if (!Object.hasOwn(value, key)) problems.push(`${where} has no ${key}`);
  const actual = Object.keys(value).filter((key) => keys.includes(key));
  if (actual.length === keys.length && actual.some((key, i) => key !== keys[i])) problems.push(`${where} fields are not in order ${keys.join(', ')}`);
  return true;
}

function sorted(values, key, where, problems) {
  for (let i = 1; i < values.length; i++) if (byCodepoint(key(values[i - 1]), key(values[i])) >= 0) { problems.push(`${where} is not sorted and unique`); return; }
}

function validateEvidence(e, where, problems) {
  if (!exactKeys(e, ['path', 'startLine', 'endLine', 'blobId', 'lineCount', 'role'], where, problems)) return;
  if (!isText(e.path)) problems.push(`${where}.path must be text`);
  if (!isLine(e.startLine) || !isLine(e.endLine) || e.endLine < e.startLine) problems.push(`${where} has an invalid line range`);
  if (!isCount(e.lineCount) || (isLine(e.endLine) && e.endLine > e.lineCount)) problems.push(`${where}.lineCount must be at least endLine`);
  if (typeof e.blobId !== 'string' || !BLOB.test(e.blobId)) problems.push(`${where}.blobId must be a git object id`);
  if (!ROLES.includes(e.role)) problems.push(`${where}.role must be one of ${ROLES.join(', ')}`);
}

function validateRecord(r, nodeIris, where, problems) {
  if (!isObject(r)) { problems.push(`${where} must be an object`); return []; }
  const keys = r.type === 'decision' ? ['type', 'id', 'evidence'] : ['type', 'id', 'subject', 'relationship', 'object', 'basis', 'evidence'];
  if (r.type !== 'decision' && r.type !== 'assertion') problems.push(`${where}.type must be assertion or decision`);
  if (!exactKeys(r, keys, where, problems)) return [];
  if (!isText(r.id)) problems.push(`${where}.id must be an IRI`);
  const named = r.type === 'decision' ? [r.id] : [r.subject, r.object];
  if (r.type === 'assertion') {
    if (!isText(r.relationship)) problems.push(`${where}.relationship must be an IRI`);
    if (r.basis !== 'direct') problems.push(`${where}.basis must be direct`);
  }
  for (const iri of named) if (!nodeIris.has(iri)) problems.push(`${where} names ${iri}, which is not in nodes`);
  if (!Array.isArray(r.evidence) || r.evidence.length === 0) problems.push(`${where}.evidence must be a non-empty array`);
  else {
    r.evidence.forEach((e, i) => validateEvidence(e, `${where}.evidence[${i}]`, problems));
    for (let i = 1; i < r.evidence.length; i++) if (compareEvidence(r.evidence[i - 1], r.evidence[i]) >= 0) { problems.push(`${where}.evidence is not sorted and unique`); break; }
  }
  return named;
}

function validateSource(s, where, problems) {
  const keys = ['id', 'origin', 'url', 'commit', 'stale', 'status', 'reason', 'leftOut', 'nodes', 'records'];
  if (!exactKeys(s, keys, where, problems)) return;
  if (typeof s.id !== 'string' || !/^[\w.-]+\/[\w.-]+$/.test(s.id)) problems.push(`${where}.id must be owner/name`);
  if (s.origin !== 'registered' && s.origin !== 'granted') problems.push(`${where}.origin must be registered or granted`);
  if (!isText(s.url)) problems.push(`${where}.url must be text`);
  if (typeof s.commit !== 'string' || !COMMIT.test(s.commit)) problems.push(`${where}.commit must be a full commit`);
  if (typeof s.stale !== 'boolean') problems.push(`${where}.stale must be a boolean`);
  if (s.stale && s.origin !== 'granted') problems.push(`${where} is stale but not granted`);
  if (!STATUSES.includes(s.status)) problems.push(`${where}.status must be one of ${STATUSES.join(', ')}`);
  else if (s.status === 'available' ? s.reason !== null : !REASONS[s.status].includes(s.reason)) problems.push(`${where}.reason ${JSON.stringify(s.reason)} does not fit status ${s.status}`);
  if (s.leftOut !== null && exactKeys(s.leftOut, LEFT_OUT_KEYS, `${where}.leftOut`, problems)) {
    for (const key of LEFT_OUT_KEYS) if (!isCount(s.leftOut[key])) problems.push(`${where}.leftOut.${key} must be a count`);
  }
  if (s.leftOut !== null && s.status !== 'available') problems.push(`${where}.leftOut must be null unless status is available`);
  if (!Array.isArray(s.nodes) || !Array.isArray(s.records)) { problems.push(`${where}.nodes and records must be arrays`); return; }
  if (s.status !== 'available' && (s.nodes.length || s.records.length)) problems.push(`${where} has records but status ${s.status}`);
  const nodeIris = new Set();
  s.nodes.forEach((n, i) => {
    const at = `${where}.nodes[${i}]`;
    if (!exactKeys(n, ['iri', 'label', 'kind', 'denotes', 'designStatus'], at, problems)) return;
    if (!isText(n.iri) || typeof n.label !== 'string' || !isText(n.kind)) problems.push(`${at} needs iri, label and kind`);
    if (n.denotes !== null && !isText(n.denotes)) problems.push(`${at}.denotes must be an IRI or null`);
    if (n.designStatus !== null && !isText(n.designStatus)) problems.push(`${at}.designStatus must be an IRI or null`);
    nodeIris.add(n.iri);
  });
  sorted(s.nodes, (n) => n?.iri ?? '', `${where}.nodes`, problems);
  const used = new Set();
  s.records.forEach((r, i) => { for (const iri of validateRecord(r, nodeIris, `${where}.records[${i}]`, problems)) used.add(iri); });
  sorted(s.records, (r) => r?.id ?? '', `${where}.records`, problems);
  for (const iri of nodeIris) if (!used.has(iri)) problems.push(`${where}.nodes has ${iri}, which no record names`);
}

/**
 * Checks a parsed projection against the closed version 1 format.
 * @param {unknown} value The parsed dist/usage.json.
 * @returns {string[]} Every problem found; empty when the projection is valid.
 */
export function validateProjection(value) {
  const problems = [];
  if (!exactKeys(value, ['schemaVersion', 'division', 'catalog', 'sources'], 'projection', problems)) return problems;
  if (value.schemaVersion !== USAGE_SCHEMA_VERSION) problems.push(`schemaVersion must be ${USAGE_SCHEMA_VERSION}`);
  if (exactKeys(value.division, ['namespace'], 'division', problems) && !/^https?:\/\//.test(value.division.namespace ?? '')) problems.push('division.namespace must be an HTTP IRI');
  if (exactKeys(value.catalog, ['sha256'], 'catalog', problems) && !SHA256.test(value.catalog.sha256 ?? '')) problems.push('catalog.sha256 must be 64 lowercase hex characters');
  if (!Array.isArray(value.sources)) { problems.push('sources must be an array'); return problems; }
  value.sources.forEach((s, i) => validateSource(s, `sources[${i}]`, problems));
  sorted(value.sources, (s) => s?.id ?? '', 'sources', problems);
  return problems;
}

/**
 * Assembles, validates and serialises the projection. A projection that fails its own validation is a builder bug.
 * @param {{namespace: string, catalogJson: string, sources: object[]}} input As for assembleProjection.
 * @returns {string} The dist/usage.json text.
 * @throws {Error} When the assembled projection is not valid version 1.
 */
export function renderUsage(input) {
  const projection = assembleProjection(input);
  const problems = validateProjection(projection);
  if (problems.length) throw new Error(`usage projection is invalid: ${problems.join('; ')}`);
  return serializeProjection(projection);
}
```

Commit: `feat: define the usage projection format`

---

## Task 2: Build and check write `dist/usage.json` (B1, B5, B17, B18, Q5)

The build lists every registered and granted source with the identity the catalog gives it, all `not-published` until I2 reads consent. `writeOutputs` and `checkOutputs` handle every key of the outputs object, so the new file is written atomically with the catalog and checked the same way (ADR 0063). `src/catalog.mjs` and the three catalog outputs do not change.

### 2.1 `test/usage-cli.test.mjs`

```js
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync, rmSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { createHash } from 'node:crypto';
import { createFixtureDivision, coreNamespace } from './fixtures/onboarding/fixture-division.mjs';
import { validateProjection } from '../src/usage-format.mjs';

const usage = (division) => JSON.parse(division.dist('usage.json'));

test('B1: a division with no sources writes a valid, empty projection', async () => {
  const division = createFixtureDivision();
  try {
    await division.run('build');
    const value = usage(division);
    assert.deepEqual(validateProjection(value), []);
    assert.deepEqual(value.sources, []);
    assert.equal(value.division.namespace, coreNamespace);
    assert.equal(value.catalog.sha256, createHash('sha256').update(division.dist('catalog.json')).digest('hex'));
  } finally { division.cleanup(); }
});

test('B5: a registered source is listed with its identity and full commit, not yet published', async () => {
  const division = createFixtureDivision();
  try {
    const { dir, commit } = division.addSource('example/booking');
    division.register('example/booking');
    await division.run('build');
    const [source] = usage(division).sources;
    assert.deepEqual(
      { id: source.id, origin: source.origin, url: source.url, commit: source.commit, stale: source.stale, status: source.status, reason: source.reason },
      { id: 'example/booking', origin: 'registered', url: dir, commit, stale: false, status: 'not-published', reason: 'consent-absent' },
    );
    assert.equal(source.commit, division.catalog().sources[0].commit);
  } finally { division.cleanup(); }
});

test('B5: a granted source is listed with its GitHub URL', async () => {
  const division = createFixtureDivision();
  try {
    const { commit } = division.addSource('example/granted');
    division.grant('example/granted');
    await division.run('build');
    const [source] = usage(division).sources;
    assert.deepEqual({ id: source.id, origin: source.origin, url: source.url, commit: source.commit }, { id: 'example/granted', origin: 'granted', url: 'https://github.com/example/granted', commit });
  } finally { division.cleanup(); }
});

test('B17: two builds of the same inputs write identical bytes', async () => {
  const division = createFixtureDivision();
  try {
    for (const id of ['example/b', 'example/a']) { division.addSource(id); division.register(id); }
    await division.run('build');
    const first = division.dist('usage.json');
    await division.run('build');
    assert.equal(division.dist('usage.json'), first);
    assert.deepEqual(usage(division).sources.map((s) => s.id), ['example/a', 'example/b']);
  } finally { division.cleanup(); }
});

test('B18: check fails and names usage.json when it is stale or missing', async () => {
  const division = createFixtureDivision();
  try {
    division.addSource('example/booking');
    division.register('example/booking');
    await division.run('build');
    await division.run('check');
    const path = join(division.root, 'dist/usage.json');
    writeFileSync(path, readFileSync(path, 'utf8').replace('"consent-absent"', '"consent-invalid"'));
    await assert.rejects(division.run('check'), /generated outputs are stale: usage\.json/);
    rmSync(path);
    await assert.rejects(division.run('check'), /generated outputs are stale: usage\.json/);
    await division.run('build');
    await division.run('check');
  } finally { division.cleanup(); }
});

test('Q5: the catalog outputs keep their shape and never mention usage', async () => {
  const division = createFixtureDivision();
  try {
    division.addSource('example/booking');
    division.register('example/booking');
    await division.run('build');
    assert.deepEqual(Object.keys(division.catalog()), ['schemaVersion', 'core', 'sources', 'concepts', 'relations', 'rules', 'importStatus', 'links']);
    for (const name of ['catalog.json', 'catalog.md', 'combined.nq']) assert.doesNotMatch(division.dist(name), /usage|publishUsage/i);
  } finally { division.cleanup(); }
});
```

### 2.2 `src/output.mjs`

```diff
--- a/src/output.mjs
+++ b/src/output.mjs
@@ -2,7 +2,10 @@
 import { join } from 'node:path';
 import { Writer } from 'n3';

-const names = ['catalog.json', 'catalog.md', 'combined.nq'];
+/** Every file under dist/ that the build generates (ADR 0063). */
+export const GENERATED_FILES = Object.freeze(['catalog.json', 'catalog.md', 'combined.nq', 'usage.json']);
+/** The same files as repository paths. */
+export const GENERATED_PATHS = Object.freeze(GENERATED_FILES.map((name) => `dist/${name}`));
 const byCodepoint = (a, b) => a < b ? -1 : a > b ? 1 : 0;
 const cell = (value) => String(value ?? '').replace(/\|/g, '\\|').replace(/\r?\n/g, ' ').trim();

@@ -51,7 +54,7 @@
 }

 export function checkOutputs(root, outputs) {
-  const stale = names.filter((name) => !existsSync(join(root, 'dist', name)) || readFileSync(join(root, 'dist', name), 'utf8') !== outputs[name]);
+  const stale = Object.keys(outputs).sort(byCodepoint).filter((name) => !existsSync(join(root, 'dist', name)) || readFileSync(join(root, 'dist', name), 'utf8') !== outputs[name]);
   if (stale.length) throw new Error(`generated outputs are stale: ${stale.join(', ')}`);
 }

@@ -61,7 +64,7 @@
   const backup = `${temporary}-previous`;
   let movedOld = false;
   try {
-    for (const name of names) writeFileSync(join(temporary, name), outputs[name]);
+    for (const name of Object.keys(outputs)) writeFileSync(join(temporary, name), outputs[name]);
     if (existsSync(destination)) { renameSync(destination, backup); movedOld = true; }
     try { renameSync(temporary, destination); }
     catch (error) {
```

### 2.3 `src/cli.mjs`

```diff
--- a/src/cli.mjs
+++ b/src/cli.mjs
@@ -13,6 +13,7 @@
 import { importGrantedSources } from './granted-sources.mjs';
 import { checkRelationships, formatProblem } from './relationships.mjs';
 import { readAtCommit } from './c4/git.mjs';
+import { USAGE_FILE, notPublished, renderUsage } from './usage-format.mjs';

 const relationshipsUsage = 'usage: node src/cli.mjs relationships check [--base <ref>]';

@@ -75,10 +76,12 @@
   const coreQuads = parseTurtle(readFileSync(join(root, 'core/ontology.ttl'), 'utf8'), namespace);
   const sources = [];
   const links = [];
+  const usageEntries = [];
   for (const source of configuredSources) {
     const resolved = resolveSource(source, overrides);
     try {
       sources.push({ id: source.id, namespace: source.namespace, commit: resolved.commit, quads: readSourceOntology(source, resolved.directory, resolved.commit) });
+      usageEntries.push({ id: source.id, origin: 'registered', url: source.url, commit: resolved.commit, stale: false, usage: notPublished() });
       if (source.linksPath) {
         const sourceLinks = loadLinks(join(root, source.linksPath));
         if (sourceLinks.some((link) => link.source !== source.id)) throw new Error(`${source.linksPath}: source does not match ${source.id}`);
@@ -90,7 +93,11 @@
   const outcomes = importGrantedSources({ repositories: discovery.repositories, published, urlFor: options.urlFor, checkoutOverrides: overrides });
   const granted = classifyGrantedSources({ discovery, outcomes, published, registeredIds, reservedNamespaces });
   const { catalog, quads } = buildCatalog({ coreQuads, sources: [...sources, ...granted.sources], links, coreNamespace: namespace, importStatus: granted.rows });
+  for (const source of granted.sources) {
+    usageEntries.push({ id: source.id, origin: 'granted', url: `https://github.com/${source.id}`, commit: source.commit, stale: source.stale, usage: notPublished() });
+  }
   const outputs = await renderOutputs(catalog, quads);
+  outputs[USAGE_FILE] = renderUsage({ namespace, catalogJson: outputs['catalog.json'], sources: usageEntries });
   if (command === 'check') {
     checkOutputs(root, outputs);
     const problems = runRelationshipsCheck({ root });
```

Commit: `feat: write and check dist/usage.json`

---

## Task 3: Treat `dist/usage.json` as generated in sync and merge policy (B21, B24)

`GENERATED_FILES` and `GENERATED_PATHS` from `src/output.mjs` replace the three hard-coded lists. The refresh pull request body gains a Usage table of sources whose status or record count changed. `prepareRefreshBody` finds changed files with `git status --porcelain --untracked-files=all`, because the first `dist/usage.json` after this feature is untracked and `git diff` would not see it (review focus 5).

### 3.1 `test/usage-governance.test.mjs`

```js
import test from 'node:test';
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { readFileSync, readdirSync } from 'node:fs';
import { join } from 'node:path';
import { createFixtureDivision } from './fixtures/onboarding/fixture-division.mjs';
import { GENERATED_FILES, GENERATED_PATHS } from '../src/output.mjs';
import { classifyRefresh } from '../src/refresh-policy.mjs';
import { evaluateMergePolicy } from '../src/merge-policy.mjs';
import { changedDistPaths, prepareRefreshBody, renderRefreshBody, usageChanges } from '../src/refresh-body.mjs';

const catalog = { schemaVersion: 1, core: { namespace: 'https://example.test/division#', version: '1', conceptCount: 0 }, sources: [], concepts: [], relations: [], rules: [], importStatus: [], links: [] };
const projection = (sources) => JSON.stringify({ sources });
const source = (id, status, records = 0, stale = false) => ({ id, status, stale, records: Array.from({ length: records }, () => ({})) });
const git = (cwd, ...args) => execFileSync('git', args, { cwd, encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] });

test('dist/usage.json is one of the generated files', () => {
  assert.deepEqual(GENERATED_FILES, ['catalog.json', 'catalog.md', 'combined.nq', 'usage.json']);
  assert.ok(GENERATED_PATHS.includes('dist/usage.json'));
});

test('B21: a refresh that changes only dist/usage.json is automatic', () => {
  const result = classifyRefresh({ previousCatalog: catalog, nextCatalog: catalog, previousNQuads: '', nextNQuads: '', changedPaths: ['dist/usage.json'] });
  assert.deepEqual(result, { mode: 'automatic', reasons: [] });
  const merge = evaluateMergePolicy({ changedPaths: ['dist/usage.json', 'dist/catalog.json'], classification: result, reviews: [], headSha: 'a'.repeat(40), stewardLogins: ['steward-one'] });
  assert.equal(merge.allowed, true);
});

test('B21: dist/usage.json cannot share a pull request with authored files', () => {
  const merge = evaluateMergePolicy({ changedPaths: ['dist/usage.json', 'README.md'], classification: { mode: 'automatic', reasons: [] }, reviews: [], headSha: 'a'.repeat(40), stewardLogins: ['steward-one'] });
  assert.equal(merge.allowed, false);
  assert.match(merge.reason, /separate pull requests/);
});

test('usageChanges lists sources whose status or record count changed', () => {
  const before = projection([source('o/a', 'not-published'), source('o/b', 'available', 2), source('o/gone', 'available', 1)]);
  const after = projection([source('o/a', 'available', 3), source('o/b', 'available', 2), source('o/new', 'invalid'), source('o/z', 'available', 1, true)]);
  assert.deepEqual(usageChanges(before, after), [
    { id: 'o/a', before: 'not-published (0)', after: 'available (3)' },
    { id: 'o/gone', before: 'available (1)', after: '—' },
    { id: 'o/new', before: '—', after: 'invalid (0)' },
    { id: 'o/z', before: '—', after: 'available, stale (1)' },
  ]);
  assert.deepEqual(usageChanges(null, projection([])), []);
});

test('the refresh body shows usage changes', () => {
  const body = renderRefreshBody({ catalog: { sources: [] }, mode: 'automatic', reasons: [], fingerprint: '0'.repeat(12), usageChanges: [{ id: 'o/a', before: '—', after: 'available (3)' }] });
  assert.match(body, /### Usage\n\n\| Source \| Before \(records\) \| After \(records\) \|/);
  assert.match(body, /\| o\/a \| — \| available \(3\) \|/);
  assert.doesNotMatch(renderRefreshBody({ catalog: { sources: [] }, mode: 'automatic', reasons: [], fingerprint: '0'.repeat(12) }), /### Usage/);
});

test('the first, untracked dist/usage.json is proposed by the sync', async () => {
  const division = createFixtureDivision();
  try {
    division.addSource('example/booking');
    division.register('example/booking');
    await division.run('build');
    const root = division.root;
    git(root, 'init', '-q', '-b', 'main');
    git(root, 'add', '--', 'core', 'links', 'division.json', 'sources.json', 'dist/catalog.json', 'dist/catalog.md', 'dist/combined.nq');
    git(root, '-c', 'user.name=Test', '-c', 'user.email=test@example.invalid', 'commit', '-q', '-m', 'before the feature');
    assert.deepEqual(changedDistPaths(root), ['dist/usage.json']);
    const bodyPath = join(root, '..', `${root.split('/').pop()}-body.md`);
    assert.equal(prepareRefreshBody(root, bodyPath), 'automatic');
    const body = readFileSync(bodyPath, 'utf8');
    assert.match(body, /\| example\/booking \| — \| not-published \(0\) \|/);
    execFileSync('rm', ['-f', bodyPath]);
  } finally { division.cleanup(); }
});

test('B24: nothing copies the projection out of the division repository', () => {
  const pages = readFileSync('.github/workflows/pages.yml', 'utf8');
  assert.deepEqual([...pages.matchAll(/^\s+path: (.+)$/gm)].map((m) => m[1].trim()), ['site']);
  const files = (dir) => readdirSync(dir, { withFileTypes: true }).flatMap((e) => (e.isDirectory() ? files(join(dir, e.name)) : [join(dir, e.name)]));
  for (const file of [...files('src/workspace'), ...files('site'), ...files('.github/workflows')]) {
    assert.doesNotMatch(readFileSync(file, 'utf8'), /usage\.json/, `${file} must not read or copy dist/usage.json`);
  }
});
```

### 3.2 `src/verify-refresh.mjs`

```diff
--- a/src/verify-refresh.mjs
+++ b/src/verify-refresh.mjs
@@ -3,9 +3,10 @@
 import { join } from 'node:path';
 import { runCli } from './cli.mjs';
 import { classifyRefresh } from './refresh-policy.mjs';
+import { GENERATED_FILES, GENERATED_PATHS } from './output.mjs';

-const names = ['catalog.json', 'catalog.md', 'combined.nq'];
-const generated = new Set(names.map((name) => `dist/${name}`));
+const names = GENERATED_FILES;
+const generated = new Set(GENERATED_PATHS);

 function regular(path) {
   try { return lstatSync(path).isFile(); } catch { return false; }
```

### 3.3 `src/merge-policy.mjs`

```diff
--- a/src/merge-policy.mjs
+++ b/src/merge-policy.mjs
@@ -2,11 +2,12 @@
 import { resolve } from 'node:path';
 import { pathToFileURL } from 'node:url';
 import { verifyRefresh } from './verify-refresh.mjs';
+import { GENERATED_PATHS } from './output.mjs';
 import { loadDivision } from './division.mjs';
 import { loadSources } from './sources.mjs';
 import { checkRelationships, formatProblem, RELATIONSHIP_LIST_PATH, TEST_LIST_PATH } from './relationships.mjs';

-const generated = new Set(['dist/catalog.json', 'dist/catalog.md', 'dist/combined.nq']);
+const generated = new Set(GENERATED_PATHS);
 export const RELATIONSHIP_GOVERNED = new Set([RELATIONSHIP_LIST_PATH, TEST_LIST_PATH]);
 const stewardGoverned = new Set(['sources.json', 'division.json', ...RELATIONSHIP_GOVERNED]);
 const RELATIONSHIP_INPUTS = ['division.json', 'core/ontology.ttl', 'sources.json', 'dist/catalog.json', RELATIONSHIP_LIST_PATH, TEST_LIST_PATH];
```

### 3.4 `src/refresh-policy.mjs`

```diff
--- a/src/refresh-policy.mjs
+++ b/src/refresh-policy.mjs
@@ -1,6 +1,7 @@
 import { Parser } from 'n3';
+import { GENERATED_PATHS } from './output.mjs';

-const generatedPaths = new Set(['dist/catalog.json', 'dist/catalog.md', 'dist/combined.nq']);
+const generatedPaths = new Set(GENERATED_PATHS);
 const coreGraph = 'urn:division-ontology:core';
 const sortJson = (values) => values.map((value) => JSON.stringify(value)).sort();
 const same = (left, right) => JSON.stringify(left) === JSON.stringify(right);
```

### 3.5 `src/refresh-body.mjs`

```diff
--- a/src/refresh-body.mjs
+++ b/src/refresh-body.mjs
@@ -4,7 +4,20 @@
 import { pathToFileURL } from 'node:url';
 import { classifyRefresh } from './refresh-policy.mjs';

-export function renderRefreshBody({ catalog, mode, reasons, fingerprint }) {
+/**
+ * Lists the sources whose usage status or record count differs between two dist/usage.json texts.
+ * @param {string|null} previousText The committed projection, or null when there is none.
+ * @param {string} nextText The freshly built projection.
+ * @returns {{id: string, before: string, after: string}[]} One row per changed source, by id.
+ */
+export function usageChanges(previousText, nextText) {
+  const read = (text) => new Map((text ? JSON.parse(text).sources : []).map((s) => [s.id, `${s.status}${s.stale ? ', stale' : ''} (${s.records.length})`]));
+  const before = read(previousText), after = read(nextText);
+  const ids = [...new Set([...before.keys(), ...after.keys()])].sort((a, b) => (a < b ? -1 : a > b ? 1 : 0));
+  return ids.filter((id) => before.get(id) !== after.get(id)).map((id) => ({ id, before: before.get(id) ?? '—', after: after.get(id) ?? '—' }));
+}
+
+export function renderRefreshBody({ catalog, mode, reasons, fingerprint, usageChanges: changes = [] }) {
   if (!/^[0-9a-f]{12}$/.test(fingerprint)) throw new Error('fingerprint must be 12 lowercase hex characters');
   const lines = [
     '## Catalog refresh', '',
@@ -17,15 +30,28 @@
     lines.push('### Import status', '', '| Source | Status | Published commit | Reason |', '| --- | --- | --- | --- |',
       ...catalog.importStatus.map((item) => `| ${item.source} | ${item.status} | ${commit(item.publishedCommit)} | ${item.reason ? `\`${`${item.reason.code}: ${item.reason.detail}`.replace(/`/g, "'").replace(/\|/g, '\\|')}\`` : ''} |`), '');
   }
+  if (changes.length) {
+    lines.push('### Usage', '', '| Source | Before (records) | After (records) |', '| --- | --- | --- |',
+      ...changes.map((change) => `| ${change.id} | ${change.before} | ${change.after} |`), '');
+  }
   if (reasons.length) lines.push('Review reasons:', '', ...reasons.map((reason) => `- ${reason}`), '');
   lines.push(`AI-Fingerprint: sha256:${fingerprint}`, '');
   return lines.join('\n');
 }

 function committed(root, path) { return execFileSync('git', ['show', `HEAD:${path}`], { cwd: root, encoding: 'utf8' }); }
+function committedOrNull(root, path) {
+  try { return execFileSync('git', ['show', `HEAD:${path}`], { cwd: root, encoding: 'utf8', stdio: ['ignore', 'pipe', 'ignore'] }); } catch { return null; }
+}
+
+// Changed, deleted and new files under dist/, so the first dist/usage.json is proposed too (ADR 0063).
+export function changedDistPaths(root) {
+  return execFileSync('git', ['status', '--porcelain', '--untracked-files=all', '--', 'dist/'], { cwd: root, encoding: 'utf8' })
+    .split('\n').filter(Boolean).map((line) => line.slice(3)).sort();
+}

 export function prepareRefreshBody(root, bodyPath) {
-  const changedPaths = execFileSync('git', ['diff', '--name-only', '--', 'dist/'], { cwd: root, encoding: 'utf8' }).trim().split('\n').filter(Boolean);
+  const changedPaths = changedDistPaths(root);
   if (!changedPaths.length) return 'none';
   const nextCatalog = JSON.parse(readFileSync(join(root, 'dist/catalog.json'), 'utf8'));
   const result = classifyRefresh({
@@ -35,7 +61,8 @@
     nextNQuads: readFileSync(join(root, 'dist/combined.nq'), 'utf8'),
     changedPaths,
   });
-  writeFileSync(bodyPath, renderRefreshBody({ catalog: nextCatalog, ...result, fingerprint: '000000000000' }));
+  const changes = usageChanges(committedOrNull(root, 'dist/usage.json'), readFileSync(join(root, 'dist/usage.json'), 'utf8'));
+  writeFileSync(bodyPath, renderRefreshBody({ catalog: nextCatalog, ...result, fingerprint: '000000000000', usageChanges: changes }));
   return result.mode;
 }

```

Commit: `feat: govern dist/usage.json as a generated catalog file`

---

## Task 4: Document the format (B19, Q6)

The format page is the contract that confluence-ontology-import#112 reads. The test checks that it names every field, status, reason code and role, and that its example passes `validateProjection`, so the page and the validator cannot drift apart.

### 4.1 `test/usage-docs.test.mjs`

````js
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { REASONS, STATUSES, ROLES, validateProjection } from '../src/usage-format.mjs';

const doc = readFileSync(new URL('../docs/usage-projection.md', import.meta.url), 'utf8');

test('B19: the format document names every field, status, reason code and role', () => {
  const fields = ['schemaVersion', 'division', 'catalog', 'sha256', 'sources', 'id', 'origin', 'url', 'commit', 'stale', 'status', 'reason',
    'leftOut', 'inferred', 'noUsageKind', 'noCoveredEvidence', 'nodes', 'records', 'iri', 'label', 'kind', 'denotes', 'designStatus',
    'type', 'subject', 'relationship', 'object', 'basis', 'evidence', 'path', 'startLine', 'endLine', 'blobId', 'lineCount', 'role'];
  for (const name of [...fields, ...STATUSES, ...Object.values(REASONS).flat(), ...ROLES]) assert.match(doc, new RegExp('`[^`]*\\b' + name + '\\b[^`]*`'), name);
});

test('B19, Q6: the document example is a valid version 1 projection', () => {
  const example = /## Example\n\n```json\n([\s\S]*?)\n```/.exec(doc);
  assert.ok(example, 'the document has a JSON example');
  assert.deepEqual(validateProjection(JSON.parse(example[1])), []);
});

test('Q6: the document says the format is closed and versioned', () => {
  assert.match(doc, /The format is closed/);
  assert.match(doc, /new version/);
});
````

### 4.2 `docs/usage-projection.md`

````markdown
# Usage projection

`dist/usage.json` is the division's UsageProjection: for each source repository, the systems, components, dependencies, deployment resources and decisions that its own knowledge graph says it uses, with the evidence lines that support each fact. `npm run build` writes it with the catalog, `npm run check` fails when it is stale, and the scheduled sync proposes it in the same generated pull request as the catalog. Nobody edits it by hand.

It is written for tools that turn usage into catalog evidence. It is not the catalog: it never holds concept definitions, file content or line text, and the catalog files are the same with or without it.

## Format, version 1

The format is closed. A reader must refuse a file whose `schemaVersion` it does not know, or that has a field this page does not list. A new field or a changed meaning is a new version.

### Top level

| Field | Value |
| --- | --- |
| `schemaVersion` | `1`. |
| `division` | `{ "namespace": <the division namespace from division.json> }`. |
| `catalog` | `{ "sha256": <64 lowercase hex characters> }`, the SHA-256 of the exact bytes of `dist/catalog.json` from the same build. |
| `sources` | One entry for every source in the catalog, registered or granted, sorted by `id`. |

### Source entry

| Field | Value |
| --- | --- |
| `id` | `owner/name`, as in the catalog. |
| `origin` | `registered` or `granted`. |
| `url` | The registered URL, or `https://github.com/<id>` for a granted source. |
| `commit` | The full 40-character commit the catalog read. |
| `stale` | `true` only for a granted source whose catalog import is stale; its usage is carried from the previous projection. |
| `status` | The SourceUsageStatus: `available`, `unavailable`, `invalid` or `not-published`. |
| `reason` | `null` when `available`; otherwise one reason code from the table below. |
| `leftOut` | When `available`, the counts of assertions left out: `{ "inferred": n, "noUsageKind": n, "noCoveredEvidence": n }`. Otherwise `null`. |
| `nodes` | The graph nodes that the records name, sorted by `iri`. Empty unless `available`. |
| `records` | The usage records, sorted by `id`. Empty unless `available`. |

### Status and reason codes

| Status | Reason | Meaning |
| --- | --- | --- |
| `available` | `null` | Consent is given and the graph was read. `records` may still be empty. |
| `not-published` | `consent-absent` | The source has not consented. Its graph was not read. |
| `not-published` | `consent-invalid` | The consent setting is present but malformed. Its graph was not read. |
| `unavailable` | `graph-not-enabled` | Consent is given, but the source graph is not enabled at this commit. |
| `unavailable` | `graph-absent` | Consent is given, but the configured graph file does not exist at this commit. |
| `unavailable` | `source-not-readable` | The source is stale and no earlier usage for this commit could be carried. |
| `invalid` | `graph-invalid` | Consent is given, but the graph or its evidence failed validation. The build log has the loader's message. |

No reason carries free text.

### Node

`{ "iri", "label", "kind", "denotes", "designStatus" }`. `kind` is an Ontology Kit kind IRI. `denotes` is the linked concept IRI or `null`. `designStatus` is the node's design status IRI (decisions and behaviours carry one), otherwise `null`.

### Record

A UsageRecord is either an assertion or a decision.

- Assertion: `{ "type": "assertion", "id", "subject", "relationship", "object", "basis": "direct", "evidence" }`. Its subject or object has a usage kind (`system`, `component`, `dependency`, `deployment-resource` or `decision` in `https://ontology-kit.dev/schema#`). Inferred assertions are never included.
- Decision: `{ "type": "decision", "id", "evidence" }`, for a decision node with its own evidence.

Every IRI a record names is in `nodes`, and every node is named by a record.

### Evidence

`{ "path", "startLine", "endLine", "blobId", "lineCount", "role" }`, sorted by path, start line, end line and role. `blobId` is the git blob id of the file at the source commit, and `lineCount` is the file's line count by the Ontology Kit's rule (newline characters, plus one when a non-empty file does not end in one), so a reader can check that the cited lines still exist. `role` is `implementation`, `test`, `selected-document`, `ontology` or `deployment`. Only evidence inside the source's configured coverage is cited.

### Ordering and serialisation

Fields appear in the order listed. Text is compared by Unicode code point. The file is `JSON.stringify(value, null, 2)` followed by one newline, so the same inputs give the same bytes.

## Example

```json
{
  "schemaVersion": 1,
  "division": {
    "namespace": "https://example.org/division#"
  },
  "catalog": {
    "sha256": "0000000000000000000000000000000000000000000000000000000000000000"
  },
  "sources": [
    {
      "id": "example/booking",
      "origin": "registered",
      "url": "https://github.com/example/booking",
      "commit": "1111111111111111111111111111111111111111",
      "stale": false,
      "status": "available",
      "reason": null,
      "leftOut": {
        "inferred": 1,
        "noUsageKind": 0,
        "noCoveredEvidence": 0
      },
      "nodes": [
        {
          "iri": "https://example.org/booking/graph#api",
          "label": "Booking API",
          "kind": "https://ontology-kit.dev/schema#component",
          "denotes": null,
          "designStatus": null
        },
        {
          "iri": "https://example.org/booking/graph#postgres",
          "label": "PostgreSQL",
          "kind": "https://ontology-kit.dev/schema#dependency",
          "denotes": null,
          "designStatus": null
        }
      ],
      "records": [
        {
          "type": "assertion",
          "id": "https://example.org/booking/graph#api-uses-postgres",
          "subject": "https://example.org/booking/graph#api",
          "relationship": "https://ontology-kit.dev/schema#uses",
          "object": "https://example.org/booking/graph#postgres",
          "basis": "direct",
          "evidence": [
            {
              "path": "src/Api/Program.cs",
              "startLine": 12,
              "endLine": 14,
              "blobId": "2222222222222222222222222222222222222222",
              "lineCount": 40,
              "role": "implementation"
            }
          ]
        }
      ]
    },
    {
      "id": "example/payments",
      "origin": "granted",
      "url": "https://github.com/example/payments",
      "commit": "3333333333333333333333333333333333333333",
      "stale": false,
      "status": "not-published",
      "reason": "consent-absent",
      "leftOut": null,
      "nodes": [],
      "records": []
    }
  ]
}
```

## Reading it

- Check `schemaVersion` first, and refuse anything other than `1`.
- Check `catalog.sha256` against the `dist/catalog.json` you read with it, so the two come from the same build.
- Treat every status other than `available` as "no usage known", never as "uses nothing". Show the reason code.
- Earlier projections are in git history; a reader that needs an older one reads `dist/usage.json` at that commit.
````

Commit: `docs: document the usage projection format`

**I1 boundary:** run `npm test`, push, and wait for CI to go green. Post the increment handoff on #441 (`node scripts/feature.mjs handoff --feature 441 --body-file <file>`), naming I1 done, B1, B5, B17–B21 and B24, and I2 as next. Then stop.
