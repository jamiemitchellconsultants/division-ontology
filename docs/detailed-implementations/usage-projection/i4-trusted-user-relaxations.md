# I4. Trusted-user relaxations: detailed implementation plan

**Inputs:**
- [Behaviours](../../features/usage-projection/02-behaviours.md). Delivered here: B27. Revisited as amended on 20 December (U17): B7 and B16, first delivered in I2. Quality attributes respected: Q1, Q3 and Q6.
- [Architecture](../../features/usage-projection/03-architecture.md). ADR [0064](../../adr/0064-let-trusted-users-relax-the-usage-projection.md), and the rules of ADRs 0060 and 0062 it amends.
- [Task overview](../../superpowers/plans/usage-projection/plan.md): read its Global constraints first.
- [I3](i3-granted-and-stale.md) is done: granted sources publish usage, consent problems are reported, and stale sources are carried.

**Branch:** `feature/usage-projection/dev-build`. **Start:** the I3 handoff is posted on #441 and CI is green.

**Every task:**
1. Write the test file shown, and run it with `node --test <file>` to see it fail.
2. Write the code, and run `npm test` to see everything pass. Where `dotnet` is not installed, run `node --test test/*.test.mjs` instead; only the C4 and impact tests that need the .NET engine may fail, and they fail the same way on `main`.
3. Review the staged diff with `git diff --cached` and `git diff --cached --check`.
4. Commit with the message given, then push.

Never stage `dist/`. A `diff` block shows the change to an existing file: apply the lines marked `+` and `-` where the unchanged lines around them show.

What is deployable at the end: the whole feature. Evidence outside covered areas is filtered and counted, stewards can choose the usage kinds, and large graphs are read without a code change. The `dist/usage.json` format is unchanged throughout.

---

## Task 14: Filter evidence outside covered areas instead of refusing the graph (B7, B16)

`loadSourceGraph` gains an option, `allowUncoveredEvidence`, off by default. With it on, the loader skips only the coverage refusal: every evidence entry's blob id, line range and role selector are still verified, and every other refusal stays. Only `projectSourceUsage` turns it on; C4 views and impact analysis call the loader as before. The projector's existing per-entry coverage check drops each uncovered entry, an assertion left with none counts under `leftOut.noCoveredEvidence`, and when the graph holds any uncovered evidence entry the build log gets one line: `coverage: dropped <n> evidence entry|entries outside covered areas`.

The usage fixture's `uncoveredEvidence` option gains `a-vendored`, a direct assertion whose only evidence is in the excluded area. Tests that used that option as their example of an invalid graph switch to a graph file that is not Turtle, which is still invalid.

### 14.1 `test/usage-coverage.test.mjs`

```js
import test from 'node:test';
import assert from 'node:assert/strict';
import { loadSourceGraph } from '../src/c4/graph.mjs';
import { projectSourceUsage } from '../src/usage.mjs';
import { G, createGraphSource, usageGraphFiles } from './fixtures/usage/source-graph.mjs';

const files = () => usageGraphFiles({ uncoveredEvidence: true });
const config = (files) => JSON.parse(files['ontology.config.json']);

function withSource(sourceFiles, run) {
  const source = createGraphSource(sourceFiles);
  try { return run(source); } finally { source.cleanup(); }
}

test('C4 views and impact are unchanged: by default the loader still refuses evidence outside covered areas', () => {
  withSource(files(), (source) => {
    assert.throws(() => loadSourceGraph({ checkout: source.dir, commit: source.commit, config: config(files()) }), /evidence path is not covered/);
  });
});

test('ADR 0064: with allowUncoveredEvidence the loader keeps uncovered evidence and still verifies it', () => {
  withSource(files(), (source) => {
    const graph = loadSourceGraph({ checkout: source.dir, commit: source.commit, config: config(files()), allowUncoveredEvidence: true });
    assert.equal(graph.status, 'available');
    assert.equal(graph.evidence.get(G + 'e-vendor').path, 'vendor/lib.ts');
  });
  const tampered = { ...files(), 'vendor/lib.ts': 'changed after the graph was written\n' };
  withSource(tampered, (source) => {
    assert.throws(() => loadSourceGraph({ checkout: source.dir, commit: source.commit, config: config(tampered), allowUncoveredEvidence: true }), /evidence blob mismatch/);
  });
});

test('B7, B16: the projection filters evidence outside covered areas instead of refusing the graph', () => {
  const lines = [];
  const usage = withSource(files(), (source) => projectSourceUsage({ checkout: source.dir, commit: source.commit, consent: { ok: true }, log: (line) => lines.push(line) }));
  assert.equal(usage.status, 'available');
  assert.equal(usage.reason, null);
  const mixed = usage.records.find((record) => record.id === G + 'a-own-relationship');
  assert.deepEqual(mixed.evidence.map((entry) => entry.path), ['src/orders-api.ts', 'src/orders-api.ts'], 'the uncovered entry is dropped');
  assert.equal(usage.records.find((record) => record.id === G + 'a-vendored'), undefined, 'an assertion with no covered evidence is left out');
  assert.deepEqual(usage.leftOut, { inferred: 2, noUsageKind: 1, noCoveredEvidence: 1 });
  assert.ok(usage.records.every((record) => record.evidence.every((entry) => !entry.path.startsWith('vendor/'))));
  assert.deepEqual(lines, ['coverage: dropped 1 evidence entry outside covered areas']);
});

test('B7: a fully covered graph writes no coverage line', () => {
  const lines = [];
  withSource(usageGraphFiles(), (source) => projectSourceUsage({ checkout: source.dir, commit: source.commit, consent: { ok: true }, log: (line) => lines.push(line) }));
  assert.deepEqual(lines, []);
});
```

### 14.2 `test/fixtures/usage/source-graph.mjs`

```diff
--- a/test/fixtures/usage/source-graph.mjs
+++ b/test/fixtures/usage/source-graph.mjs
@@ -64,7 +64,8 @@
  * Included: a-depends (B2), a-implements (B3), a-own-relationship (B4, two evidence entries), decisions adr-1 and adr-2 (B10).
  * Left out: a-depends-inferred and a-only-inferred (inferred), a-calls (no usage kind).
  * @param {{conceptIri?: string, uncoveredEvidence?: boolean}} [options] conceptIri is what orders-api denotes;
- *   uncoveredEvidence adds evidence in an excluded area, which makes the graph invalid (B7).
+ *   uncoveredEvidence adds evidence in an excluded area: a third evidence entry on a-own-relationship, and a-vendored,
+ *   whose only evidence is there. The usage projection drops that evidence (B7); C4 views refuse the graph.
  * @returns {Record<string, string>} Repository paths and their text, ready for commitSource.
  */
 export function usageGraphFiles({ conceptIri = 'https://example.test/example-booking#Thing', uncoveredEvidence = false } = {}) {
@@ -94,6 +95,7 @@
     assertion('a-calls', 'place-order', 'kit:calls', 'charge', 'direct', ['e-symbols']),
     assertion('a-own-relationship', 'orders-api', '<https://example.test/booking/relationships#reads-from>', 'pg', 'direct',
       uncoveredEvidence ? ['e-api-db', 'e-api', 'e-vendor'] : ['e-api-db', 'e-api']),
+    ...(uncoveredEvidence ? [assertion('a-vendored', 'orders-api', 'kit:depends-on', 'pg', 'direct', ['e-vendor'])] : []),
     '',
   ].join('\n');
   return { ...FILES, 'ontology.config.json': `${JSON.stringify(config, null, 2)}\n`, 'graph/graph.ttl': turtle };
```

### 14.3 `test/usage-status.test.mjs`

```diff
--- a/test/usage-status.test.mjs
+++ b/test/usage-status.test.mjs
@@ -37,7 +37,6 @@
   'invalid Turtle': () => ({ ...usageGraphFiles(), 'graph/graph.ttl': '@prefix : <x> . this is not turtle' }),
   'invalid ontology.config.json': () => ({ ...usageGraphFiles(), 'ontology.config.json': '{ not json' }),
   'an evidence blob that does not match its file': () => ({ ...usageGraphFiles(), 'src/symbols.ts': 'changed after the graph was written\n' }),
-  'evidence outside covered areas (B7)': () => usageGraphFiles({ uncoveredEvidence: true }),
 };
 for (const [name, files] of Object.entries(invalidCases)) {
   test(`B16, B15: ${name} is invalid, with the message only in the log`, () => {
```

### 14.4 `test/usage-registered.test.mjs`

```diff
--- a/test/usage-registered.test.mjs
+++ b/test/usage-registered.test.mjs
@@ -19,7 +19,7 @@
 }

 test('B11: a registered source without publishUsage is not published and its graph is not read', async () => {
-  const { division, entry, lines } = await build({ extra: {}, files: usageGraphFiles({ uncoveredEvidence: true }) });
+  const { division, entry, lines } = await build({ extra: {}, files: { ...usageGraphFiles(), 'graph/graph.ttl': '@prefix : <x> . this is not turtle' } });
   try {
     assert.deepEqual({ status: entry.status, reason: entry.reason, records: entry.records }, { status: 'not-published', reason: 'consent-absent', records: [] });
     assert.deepEqual(lines, [], 'the invalid graph was never loaded');
@@ -52,7 +52,7 @@
 });

 test('B16: an invalid graph does not fail the build; the source is listed invalid and the catalog is published', async () => {
-  const { division, entry, lines } = await build({ extra: { publishUsage: true }, files: usageGraphFiles({ uncoveredEvidence: true }) });
+  const { division, entry, lines } = await build({ extra: { publishUsage: true }, files: { ...usageGraphFiles(), 'graph/graph.ttl': '@prefix : <x> . this is not turtle' } });
   try {
     assert.deepEqual({ status: entry.status, reason: entry.reason, leftOut: entry.leftOut, records: entry.records },
       { status: 'invalid', reason: 'graph-invalid', leftOut: null, records: [] });
```

### 14.5 `test/usage-stale.test.mjs`

```diff
--- a/test/usage-stale.test.mjs
+++ b/test/usage-stale.test.mjs
@@ -94,7 +94,7 @@
     const registered = {
       'example/not-published': [{}, usageGraphFiles()],
       'example/not-enabled': [{ publishUsage: true }, { 'ontology.config.json': '{"sourceGraph":{"enabled":false}}' }],
-      'example/invalid': [{ publishUsage: true }, usageGraphFiles({ uncoveredEvidence: true })],
+      'example/invalid': [{ publishUsage: true }, { ...usageGraphFiles(), 'graph/graph.ttl': '@prefix : <x> . this is not turtle' }],
       'example/no-records': [{ publishUsage: true }, emptyGraph],
     };
     for (const [id, [extra, files]] of Object.entries(registered)) {
```

### 14.6 `src/c4/graph.mjs`

```diff
--- a/src/c4/graph.mjs
+++ b/src/c4/graph.mjs
@@ -22,7 +22,7 @@
   if(found[1]?.priority===found[0].priority && found[1].status!==found[0].status) throw new Error('conflicting coverage priority');
   const c=found[0]; return {status:c.status,reason:c.reason,coverageIri:c.iri};
 }
-export function loadSourceGraph({checkout,commit,config}) {
+export function loadSourceGraph({checkout,commit,config,allowUncoveredEvidence=false}) {
   const cfg=config?.sourceGraph;
   if(!cfg?.enabled) return {status:'unavailable',reason:'Source graph not enabled',nodes:new Map(),assertions:new Map(),evidence:new Map(),coverage:[]};
   const entries=listAtCommit(checkout,commit,cfg.root);
@@ -77,7 +77,8 @@
     const lineCount=content.split('\n').length-1+(content.length>0&&!content.endsWith('\n')?1:0);
     if(!Number.isSafeInteger(startLine)||!Number.isSafeInteger(endLine)||startLine<1||endLine<startLine||endLine>lineCount) throw new Error('invalid evidence line range');
     if(!Array.isArray(cfg.evidence?.[role]) || !cfg.evidence[role].some(selector=>matches(selector,path))) throw new Error(`evidence role selector mismatch on ${iri}: ${roleIri}`);
-    if(coverageFor(graph,path).status!=='covered') throw new Error('evidence path is not covered');
+    // The usage projection filters uncovered evidence instead of refusing the graph (ADR 0064); C4 views and impact keep refusing it.
+    if(!allowUncoveredEvidence && coverageFor(graph,path).status!=='covered') throw new Error('evidence path is not covered');
     evidence.set(iri,{iri,path,startLine,endLine,blobId,role});
     lineCounts.set(path,lineCount);
   }
```

### 14.7 `src/usage.mjs`

```diff
--- a/src/usage.mjs
+++ b/src/usage.mjs
@@ -109,7 +109,7 @@
     return { failure: invalid(log, `ontology.config.json: ${error.message}`) };
   }
   try {
-    const graph = loadSourceGraph({ checkout, commit, config });
+    const graph = loadSourceGraph({ checkout, commit, config, allowUncoveredEvidence: true });
     if (graph.status === 'unavailable') {
       return { failure: unavailable(graph.reason === 'Source graph not enabled' ? 'graph-not-enabled' : 'graph-absent') };
     }
@@ -159,6 +159,8 @@
     records.push({ type: 'decision', id: node.iri, evidence });
     named.add(node.iri);
   }
+  const uncovered = [...graph.evidence.values()].filter((entry) => coverageFor(graph, entry.path).status !== 'covered').length;
+  if (uncovered) log(`coverage: dropped ${uncovered} evidence ${uncovered === 1 ? 'entry' : 'entries'} outside covered areas`);
   const nodes = [...named].map((iri) => {
     const node = graph.nodes.get(iri);
     return { iri, label: node.label, kind: node.kind, denotes: node.denotes ?? null, designStatus: node.designStatus ?? null };
```

Commit: `feat: filter uncovered usage evidence instead of refusing the graph`

---

## Task 15: Stewards choose the usage kinds (B27)

`division.json` may hold `usageKinds`, a non-empty list of distinct absolute kind IRIs. `validateDivision` accepts the key, refuses a malformed list with one message, and returns `usageKinds` only when it is set, so existing callers see the same object. The build reads it once, defaulting to `USAGE_KINDS`, writes one build log line for each kind outside the Ontology Kit schema (`KIT_KINDS`, the eleven kinds of the kit's graph schema), and passes the list to every registered and granted projection. Decision records do not depend on the list (B10).

### 15.1 `test/usage-kinds.test.mjs`

```js
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { validateDivision } from '../src/division.mjs';
import { evaluateMergePolicy } from '../src/merge-policy.mjs';
import { USAGE_KINDS } from '../src/usage-format.mjs';
import { KIT_KINDS, kindsOutsideKit, projectSourceUsage } from '../src/usage.mjs';
import { createFixtureDivision } from './fixtures/onboarding/fixture-division.mjs';
import { G, KIT, createGraphSource, usageGraphFiles } from './fixtures/usage/source-graph.mjs';

const valid = { namespace: 'https://example.test/division#', stewards: ['steward-one'] };
const CUSTOM = 'https://example.test/kinds#service';

test('B27: division.json may list usage kinds, and validateDivision returns them', () => {
  assert.deepEqual(validateDivision({ ...valid, usageKinds: [KIT + 'source-symbol', CUSTOM] }), { ...valid, usageKinds: [KIT + 'source-symbol', CUSTOM] });
  assert.deepEqual(validateDivision(valid), valid, 'no key, no usageKinds');
});

test('ADR 0064: a malformed usageKinds list is refused', () => {
  for (const usageKinds of [[], 'kit:system', [KIT + 'system', KIT + 'system'], ['system'], [1], [null]]) {
    assert.throws(() => validateDivision({ ...valid, usageKinds }), /usageKinds must be a non-empty list of distinct absolute kind IRIs/, JSON.stringify(usageKinds));
  }
});

test('ADR 0064: the five defaults are kit kinds, and other kinds are reported', () => {
  assert.deepEqual(kindsOutsideKit(USAGE_KINDS), []);
  assert.equal(KIT_KINDS.length, 11);
  assert.deepEqual(kindsOutsideKit([KIT + 'test', CUSTOM]), [CUSTOM]);
});

function project(usageKinds) {
  const source = createGraphSource(usageGraphFiles());
  try { return projectSourceUsage({ checkout: source.dir, commit: source.commit, consent: { ok: true }, usageKinds }); } finally { source.cleanup(); }
}

test('B27: the projector includes assertions by the division\'s kinds, counts against them, and keeps decision records', () => {
  const usage = project([KIT + 'source-symbol']);
  const ids = usage.records.map((record) => record.id).sort();
  assert.deepEqual(ids, [G + 'a-calls', G + 'adr-1', G + 'adr-2']);
  assert.deepEqual(usage.leftOut, { inferred: 2, noUsageKind: 3, noCoveredEvidence: 0 });
  assert.deepEqual(project(undefined).records.length, 5, 'without a list the defaults apply (B3)');
});

test('B27: a division\'s usage kinds reach every source in the build, and a non-kit kind is noted once', async () => {
  const division = createFixtureDivision();
  try {
    division.addSource('example/booking');
    division.commitSource('example/booking', usageGraphFiles());
    division.register('example/booking', { publishUsage: true });
    const path = join(division.root, 'division.json');
    writeFileSync(path, JSON.stringify({ ...JSON.parse(readFileSync(path, 'utf8')), usageKinds: [KIT + 'source-symbol', CUSTOM] }));
    const lines = [];
    await division.run('build', { log: (line) => lines.push(line) });
    const entry = JSON.parse(division.dist('usage.json')).sources[0];
    assert.ok(entry.records.some((record) => record.id === G + 'a-calls'));
    assert.ok(!entry.records.some((record) => record.id === G + 'a-depends'));
    assert.deepEqual(lines, [`usage kinds: ${CUSTOM} is not an Ontology Kit kind`]);
    await division.run('check', { log: () => {} });
  } finally { division.cleanup(); }
});

test('B27: choosing usage kinds is a steward-reviewed change to division.json', () => {
  const decision = evaluateMergePolicy({ changedPaths: ['division.json'], classification: { mode: 'review', reasons: [] }, reviews: [], headSha: 'a'.repeat(40), stewardLogins: ['steward-one'] });
  assert.equal(decision.allowed, false);
});
```

### 15.2 `src/division.mjs`

```diff
--- a/src/division.mjs
+++ b/src/division.mjs
@@ -2,12 +2,23 @@
 import { join } from 'node:path';

 const githubLogin = /^[A-Za-z0-9](?:[A-Za-z0-9-]{0,38})$/;
-const keys = new Set(['namespace', 'stewards']);
+const keys = new Set(['namespace', 'stewards', 'usageKinds']);

+const isAbsoluteIri = (value) => {
+  try { new URL(value); return true; } catch { return false; }
+};
+
+/**
+ * Validates division.json.
+ * @param {unknown} value The parsed division.json.
+ * @returns {{namespace: string, stewards: string[], usageKinds?: string[]}} The division settings; usageKinds only when
+ *   the stewards set it (feature #441, ADR 0064).
+ * @throws {Error} When a key is unknown or a value is malformed.
+ */
 export function validateDivision(value) {
   if (!value || typeof value !== 'object' || Array.isArray(value)) throw new Error('division.json must be a JSON object');
   for (const key of Object.keys(value)) if (!keys.has(key)) throw new Error(`division.json has unknown key ${key}`);
-  const { namespace, stewards } = value;
+  const { namespace, stewards, usageKinds } = value;
   let url;
   try { url = new URL(namespace); } catch { throw new Error('division.json namespace must be an absolute https IRI ending in # or /'); }
   if (url.protocol !== 'https:' || !/[#/]$/.test(namespace)) throw new Error('division.json namespace must be an absolute https IRI ending in # or /');
@@ -15,9 +26,19 @@
     throw new Error('division.json stewards must be a non-empty list of GitHub logins');
   }
   if (new Set(stewards.map((login) => login.toLowerCase())).size !== stewards.length) throw new Error('division.json stewards must be distinct');
-  return { namespace, stewards: [...stewards] };
+  if (usageKinds !== undefined && !(Array.isArray(usageKinds) && usageKinds.length > 0
+    && usageKinds.every((kind) => typeof kind === 'string' && isAbsoluteIri(kind)) && new Set(usageKinds).size === usageKinds.length)) {
+    throw new Error('division.json usageKinds must be a non-empty list of distinct absolute kind IRIs');
+  }
+  return { namespace, stewards: [...stewards], ...(usageKinds === undefined ? {} : { usageKinds: [...usageKinds] }) };
 }

+/**
+ * Reads and validates a division's division.json.
+ * @param {string} root The division repository root.
+ * @returns {{namespace: string, stewards: string[], usageKinds?: string[]}} The division settings.
+ * @throws {Error} When the file is missing, is not JSON, or is invalid.
+ */
 export function loadDivision(root) {
   return validateDivision(JSON.parse(readFileSync(join(root, 'division.json'), 'utf8')));
 }
```

### 15.3 `src/usage.mjs`

```diff
--- a/src/usage.mjs
+++ b/src/usage.mjs
@@ -12,9 +12,21 @@
 export const GRANTED_CONSENT_MAX_BYTES = 16384;

 const DECISION = KIT + 'decision';
-const usageKinds = new Set(USAGE_KINDS);
 const GIT_COMMIT_FAILURE = /^(?:unavailable|invalid) commit\b/;

+/** Every graph kind the Ontology Kit schema defines; a division may list others (ADR 0064). */
+export const KIT_KINDS = ['concept', 'source-file', 'source-symbol', 'test', 'dependency', 'document', 'deployment-resource', 'system', 'component', 'behaviour', 'decision']
+  .map((kind) => KIT + kind);
+
+/**
+ * The usage kinds a division lists that the Ontology Kit schema does not define, for a build log note.
+ * @param {string[]} usageKinds The division's usage kinds.
+ * @returns {string[]} The kinds outside the kit schema, in the division's order.
+ */
+export function kindsOutsideKit(usageKinds) {
+  return usageKinds.filter((kind) => !KIT_KINDS.includes(kind));
+}
+
 const GRANTED_KEYS = new Set(['schemaVersion', 'publishUsage', 'divisions']);

 const typeName = (value) => (value === null ? 'null' : Array.isArray(value) ? 'list' : typeof value);
@@ -129,24 +141,26 @@

 /**
  * Projects one source's usage from its source graph, inside the open checkout (ADR 0062).
- * @param {{checkout: string, commit: string, consent: {ok: boolean, reason?: string, warnings?: string[]}, log?: (line: string) => void}} input
- *   The verified checkout, the commit the catalog reads, the source's consent and a build log writer. The consent's
+ * @param {{checkout: string, commit: string, consent: {ok: boolean, reason?: string, warnings?: string[]}, log?: (line: string) => void,
+ *   usageKinds?: string[]}} input The verified checkout, the commit the catalog reads, the source's consent, a build log
+ *   writer, and the division's usage kinds (the five defaults unless division.json lists others, B27). The consent's
  *   warnings go to the build log first (B25).
  * @returns {{status: string, reason: string|null, leftOut: object|null, nodes: object[], records: object[]}} The Usage.
  * @throws {InfrastructureError} When git or the file system fails, so the build stops instead of publishing a wrong status.
  */
-export function projectSourceUsage({ checkout, commit, consent, log = () => {} }) {
+export function projectSourceUsage({ checkout, commit, consent, log = () => {}, usageKinds = USAGE_KINDS }) {
   for (const warning of consent.warnings ?? []) log(warning);
   if (!consent.ok) return notPublished(consent.reason);
   const { graph, failure } = readGraph(checkout, commit, log);
   if (failure) return failure;
+  const kinds = new Set(usageKinds);
   const leftOut = { inferred: 0, noUsageKind: 0, noCoveredEvidence: 0 };
   const records = [];
   const named = new Set();
   for (const assertion of graph.assertions.values()) {
     if (assertion.basis !== 'direct') { leftOut.inferred++; continue; }
-    const kinds = [graph.nodes.get(assertion.subject).kind, graph.nodes.get(assertion.object).kind];
-    if (!kinds.some((kind) => usageKinds.has(kind))) { leftOut.noUsageKind++; continue; }
+    const ends = [graph.nodes.get(assertion.subject).kind, graph.nodes.get(assertion.object).kind];
+    if (!ends.some((kind) => kinds.has(kind))) { leftOut.noUsageKind++; continue; }
     const evidence = coveredEvidence(graph, assertion.evidenceIris);
     if (!evidence.length) { leftOut.noCoveredEvidence++; continue; }
     records.push({ type: 'assertion', id: assertion.iri, subject: assertion.subject, relationship: assertion.relationship, object: assertion.object, basis: 'direct', evidence });
```

### 15.4 `src/granted-sources.mjs`

```diff
--- a/src/granted-sources.mjs
+++ b/src/granted-sources.mjs
@@ -29,7 +29,7 @@
   return null;
 }

-function importOne(repository, urlFor, checkoutOverrides, log, divisionNamespace) {
+function importOne(repository, urlFor, checkoutOverrides, log, divisionNamespace, usageKinds) {
   const { id, defaultBranch } = repository;
   let resolved;
   try { resolved = resolveSource({ id, url: urlFor(id), ref: defaultBranch }, checkoutOverrides); }
@@ -45,7 +45,7 @@
       if (foreign) return { id, attemptedCommit: commit, result: { ok: false, reason: reason('concept-outside-namespace', foreign) } };
       // Usage is read while the checkout is open; it never changes the import result (ADRs 0061, 0062).
       const consent = readGrantedConsent({ checkout: directory, commit, git, namespace: divisionNamespace });
-      const usage = projectSourceUsage({ checkout: directory, commit, consent, log: (line) => log(`${id}: ${line}`) });
+      const usage = projectSourceUsage({ checkout: directory, commit, consent, log: (line) => log(`${id}: ${line}`), usageKinds });
       return { id, attemptedCommit: commit, result: { ok: true, namespace, quads }, usage };
     } catch (error) {
       if (!REASON_CODES.includes(error.code)) throw error;
@@ -57,9 +57,9 @@
   } finally { resolved.cleanup(); }
 }

-export function importGrantedSources({ repositories, published, urlFor = (id) => `https://github.com/${id}.git`, checkoutOverrides = new Map(), log = () => {}, divisionNamespace }) {
+export function importGrantedSources({ repositories, published, urlFor = (id) => `https://github.com/${id}.git`, checkoutOverrides = new Map(), log = () => {}, divisionNamespace, usageKinds }) {
   return [...repositories]
     .sort((a, b) => byCodepoint(a.id, b.id))
     .filter((repository) => repository.hasConfig || published.has(repository.id))
-    .map((repository) => importOne(repository, urlFor, checkoutOverrides, log, divisionNamespace));
+    .map((repository) => importOne(repository, urlFor, checkoutOverrides, log, divisionNamespace, usageKinds));
 }
```

### 15.5 `src/cli.mjs`

```diff
--- a/src/cli.mjs
+++ b/src/cli.mjs
@@ -13,8 +13,8 @@
 import { importGrantedSources } from './granted-sources.mjs';
 import { checkRelationships, formatProblem } from './relationships.mjs';
 import { readAtCommit } from './c4/git.mjs';
-import { USAGE_FILE, renderUsage } from './usage-format.mjs';
-import { carryStaleUsage, projectSourceUsage, readPublishedUsage, registeredConsent } from './usage.mjs';
+import { USAGE_FILE, USAGE_KINDS, renderUsage } from './usage-format.mjs';
+import { carryStaleUsage, kindsOutsideKit, projectSourceUsage, readPublishedUsage, registeredConsent } from './usage.mjs';

 const relationshipsUsage = 'usage: node src/cli.mjs relationships check [--base <ref>]';

@@ -63,7 +63,7 @@
   const root = resolve(options.root ?? process.cwd());
   const env = options.env ?? process.env;
   const { command, overrides } = argumentsFor(argv);
-  const { namespace } = loadDivision(root);
+  const { namespace, usageKinds = USAGE_KINDS } = loadDivision(root);
   const configuredSources = loadSources(join(root, 'sources.json'));
   const registeredIds = new Set(configuredSources.map((source) => source.id));
   const published = readPublishedState(root);
@@ -80,11 +80,12 @@
   const sources = [];
   const links = [];
   const usageEntries = [];
+  for (const kind of kindsOutsideKit(usageKinds)) log(`usage kinds: ${kind} is not an Ontology Kit kind`);
   for (const source of configuredSources) {
     const resolved = resolveSource(source, overrides);
     try {
       sources.push({ id: source.id, namespace: source.namespace, commit: resolved.commit, quads: readSourceOntology(source, resolved.directory, resolved.commit) });
-      const usage = projectSourceUsage({ checkout: resolved.directory, commit: resolved.commit, consent: registeredConsent(source), log: (line) => log(`${source.id}: ${line}`) });
+      const usage = projectSourceUsage({ checkout: resolved.directory, commit: resolved.commit, consent: registeredConsent(source), log: (line) => log(`${source.id}: ${line}`), usageKinds });
       usageEntries.push({ id: source.id, origin: 'registered', url: source.url, commit: resolved.commit, stale: false, usage });
       if (source.linksPath) {
         const sourceLinks = loadLinks(join(root, source.linksPath));
@@ -94,7 +95,7 @@
     } finally { resolved.cleanup(); }
   }
   const reservedNamespaces = new Map([[namespace, 'division core'], ...configuredSources.map((source) => [source.namespace, source.id])]);
-  const outcomes = importGrantedSources({ repositories: discovery.repositories, published, urlFor: options.urlFor, checkoutOverrides: overrides, log, divisionNamespace: namespace });
+  const outcomes = importGrantedSources({ repositories: discovery.repositories, published, urlFor: options.urlFor, checkoutOverrides: overrides, log, divisionNamespace: namespace, usageKinds });
   const granted = classifyGrantedSources({ discovery, outcomes, published, registeredIds, reservedNamespaces });
   const { catalog, quads } = buildCatalog({ coreQuads, sources: [...sources, ...granted.sources], links, coreNamespace: namespace, importStatus: granted.rows });
   const importedUsage = new Map(outcomes.map((outcome) => [outcome.id, outcome.usage]));
```

Commit: `feat: let stewards choose the usage kinds`

---

## Task 16: Size the git output buffer for large graphs (Q1)

Git output is read with a 1 GiB buffer, or the whole number of MiB in `DIVISION_ONTOLOGY_GIT_MAX_BUFFER_MB`. Any other value of the variable is an `InfrastructureError`. Output beyond the buffer (`ENOBUFS`) becomes an `InfrastructureError` whose message names the variable, so it fails the build instead of making the graph invalid (ADR 0062 rule 3). The buffer is read on every git call, so a test can change the variable.

### 16.1 `test/usage-git-buffer.test.mjs`

```js
import test from 'node:test';
import assert from 'node:assert/strict';
import { GIT_MAX_BUFFER_ENV, gitMaxBuffer } from '../src/c4/git.mjs';
import { InfrastructureError } from '../src/errors.mjs';
import { projectSourceUsage } from '../src/usage.mjs';
import { createGraphSource, usageGraphFiles } from './fixtures/usage/source-graph.mjs';

const MIB = 1024 * 1024;

test('ADR 0064: git output is read with a 1 GiB buffer by default, or the MiB the environment sets', () => {
  assert.equal(gitMaxBuffer({}), 1024 * MIB);
  assert.equal(gitMaxBuffer({ [GIT_MAX_BUFFER_ENV]: '' }), 1024 * MIB);
  assert.equal(gitMaxBuffer({ [GIT_MAX_BUFFER_ENV]: '2048' }), 2048 * MIB);
  for (const value of ['0', '-1', '1.5', 'lots', ' 64']) {
    assert.throws(() => gitMaxBuffer({ [GIT_MAX_BUFFER_ENV]: value }), (error) => error instanceof InfrastructureError && error.message.includes(GIT_MAX_BUFFER_ENV), value);
  }
});

test('ADR 0064: output beyond the buffer fails the build and names the variable, never making the graph invalid', () => {
  const files = usageGraphFiles();
  files['graph/graph.ttl'] = `# ${'x'.repeat(2 * MIB)}\n${files['graph/graph.ttl']}`;
  const source = createGraphSource(files);
  const before = process.env[GIT_MAX_BUFFER_ENV];
  try {
    process.env[GIT_MAX_BUFFER_ENV] = '1';
    assert.throws(() => projectSourceUsage({ checkout: source.dir, commit: source.commit, consent: { ok: true } }),
      (error) => error instanceof InfrastructureError && error.message.includes(`set ${GIT_MAX_BUFFER_ENV}`));
    process.env[GIT_MAX_BUFFER_ENV] = '8';
    assert.equal(projectSourceUsage({ checkout: source.dir, commit: source.commit, consent: { ok: true } }).status, 'available');
  } finally {
    if (before === undefined) delete process.env[GIT_MAX_BUFFER_ENV]; else process.env[GIT_MAX_BUFFER_ENV] = before;
    source.cleanup();
  }
});
```

### 16.2 `src/c4/git.mjs`

```diff
--- a/src/c4/git.mjs
+++ b/src/c4/git.mjs
@@ -1,11 +1,37 @@
 import {execFileSync} from 'node:child_process';
 import {isAbsolute} from 'node:path';
 import {realpathSync} from 'node:fs';
+import {InfrastructureError} from '../errors.mjs';

 const sha = /^[0-9a-f]{40}$/;
-// Graph files of a reference-size source exceed the 1 MiB default buffer (feature #441, Q1).
-const MAX_BUFFER = 256 * 1024 * 1024;
-function run(root, args) { return execFileSync('git', args, {cwd:root, encoding:'utf8', stdio:['ignore','pipe','pipe'], maxBuffer:MAX_BUFFER}); }
+const MIB = 1024 * 1024;
+/** The environment variable that sets the git output buffer, in MiB (feature #441, ADR 0064). */
+export const GIT_MAX_BUFFER_ENV = 'DIVISION_ONTOLOGY_GIT_MAX_BUFFER_MB';
+/** The default git output buffer, in MiB: large enough for reference-size source graphs (Q1). */
+export const GIT_MAX_BUFFER_DEFAULT_MB = 1024;
+
+/**
+ * The git output buffer size in bytes: the default, or the whole number of MiB the environment sets.
+ * @param {Record<string, string|undefined>} [env] The environment to read.
+ * @returns {number} The buffer size in bytes.
+ * @throws {InfrastructureError} When the variable is set to anything but a positive whole number.
+ */
+export function gitMaxBuffer(env = process.env) {
+  const raw = env[GIT_MAX_BUFFER_ENV];
+  if (raw === undefined || raw === '') return GIT_MAX_BUFFER_DEFAULT_MB * MIB;
+  if (!/^[1-9][0-9]*$/.test(raw)) throw new InfrastructureError(`${GIT_MAX_BUFFER_ENV} must be a positive whole number of MiB`);
+  return Number(raw) * MIB;
+}
+
+function run(root, args) {
+  const maxBuffer = gitMaxBuffer();
+  try { return execFileSync('git', args, {cwd:root, encoding:'utf8', stdio:['ignore','pipe','pipe'], maxBuffer}); }
+  catch (error) {
+    // Output beyond the buffer stays a git failure, which fails the build (ADR 0062); the message says how to raise it.
+    if (error?.code === 'ENOBUFS') throw new InfrastructureError(`git output exceeded ${maxBuffer / MIB} MiB; set ${GIT_MAX_BUFFER_ENV} to read larger files`, { cause: error });
+    throw error;
+  }
+}
 function commitOk(root, commit) {
   if (!sha.test(commit)) throw new Error('invalid commit');
   try { run(root,['cat-file','-e',`${commit}^{commit}`]); } catch { throw new Error(`unavailable commit ${commit}`); }
```

Commit: `feat: size the git output buffer for large source graphs`

---

## Task 17: Document usage kinds, coverage filtering and large sources (B7, B27, Q6)

The README's "three files" sentence predates `dist/usage.json`, so it now says "the generated files".

### 17.1 `test/usage-relaxation-docs.test.mjs`

````js
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { GIT_MAX_BUFFER_ENV } from '../src/c4/git.mjs';

const read = (path) => readFileSync(new URL(`../${path}`, import.meta.url), 'utf8');

test('B27: the documentation describes usageKinds, its example and its review', () => {
  const format = read('docs/usage-projection.md');
  assert.match(format, /## Choosing usage kinds/);
  const example = /## Choosing usage kinds[\s\S]*?```json\n([\s\S]*?)```/.exec(format)[1];
  assert.ok(Array.isArray(JSON.parse(example).usageKinds));
  assert.match(read('GOVERNANCE.md'), /`usageKinds` in `division\.json`/);
});

test('B7: the documentation says uncovered evidence is dropped and counted, not a reason to refuse the graph', () => {
  for (const path of ['docs/usage-projection.md', 'GOVERNANCE.md']) assert.match(read(path), /build log/, path);
  assert.match(read('docs/usage-projection.md'), /never a reason to treat the graph as invalid/);
});

test('ADR 0064: the documentation names the git buffer variable', () => {
  for (const path of ['docs/usage-projection.md', 'README.md']) assert.ok(read(path).includes(GIT_MAX_BUFFER_ENV), path);
});
````

### 17.2 `docs/usage-projection.md`

````diff
--- a/docs/usage-projection.md
+++ b/docs/usage-projection.md
@@ -54,14 +54,14 @@

 A UsageRecord is either an assertion or a decision.

-- Assertion: `{ "type": "assertion", "id", "subject", "relationship", "object", "basis": "direct", "evidence" }`. Its subject or object has a usage kind (`system`, `component`, `dependency`, `deployment-resource` or `decision` in `https://ontology-kit.dev/schema#`). Inferred assertions are never included.
+- Assertion: `{ "type": "assertion", "id", "subject", "relationship", "object", "basis": "direct", "evidence" }`. Its subject or object has one of the division's usage kinds: by default `system`, `component`, `dependency`, `deployment-resource` and `decision` in `https://ontology-kit.dev/schema#`, or the kind IRIs listed in `usageKinds` in the division's `division.json`. The projection does not repeat the list; a reader that needs it reads `division.json` at the same division commit. Inferred assertions are never included, and decision records do not depend on the list.
 - Decision: `{ "type": "decision", "id", "evidence" }`, for a decision node with its own evidence.

 Every IRI a record names is in `nodes`, and every node is named by a record.

 ### Evidence

-`{ "path", "startLine", "endLine", "blobId", "lineCount", "role" }`, sorted by path, start line, end line and role. `blobId` is the git blob id of the file at the source commit, and `lineCount` is the file's line count by the Ontology Kit's rule (newline characters, plus one when a non-empty file does not end in one), so a reader can check that the cited lines still exist. `role` is `implementation`, `test`, `selected-document`, `ontology` or `deployment`. Only evidence inside the source's configured coverage is cited.
+`{ "path", "startLine", "endLine", "blobId", "lineCount", "role" }`, sorted by path, start line, end line and role. `blobId` is the git blob id of the file at the source commit, and `lineCount` is the file's line count by the Ontology Kit's rule (newline characters, plus one when a non-empty file does not end in one), so a reader can check that the cited lines still exist. `role` is `implementation`, `test`, `selected-document`, `ontology` or `deployment`. Only evidence inside the source's configured coverage is cited. Evidence outside it is dropped, never a reason to treat the graph as invalid, even though the Ontology Kit's own checker refuses such a graph; an assertion left with none is counted in `noCoveredEvidence`, and the build log gives each source's count of dropped entries.

 ### Ordering and serialisation

@@ -156,6 +156,24 @@
 - **Withdrawal:** removing consent removes the source's records from the next projection. Earlier projections stay in each division's git history; withdrawing consent does not remove them.
 - **Stale:** a granted source the catalog carries as stale keeps its last published usage unchanged, with `stale: true`. If there is none for the carried commit, it is `unavailable` with `source-not-readable`.

+## Choosing usage kinds
+
+Stewards can replace the default usage kinds by adding `usageKinds` to `division.json`, a non-empty list of distinct absolute kind IRIs:
+
+```json
+{
+  "namespace": "https://division.example/ontology#",
+  "stewards": ["steward-one"],
+  "usageKinds": ["https://ontology-kit.dev/schema#component", "https://ontology-kit.dev/schema#source-symbol"]
+}
+```
+
+The list applies to every source in the division, and `leftOut.noUsageKind` counts against it. A kind the Ontology Kit schema does not define is allowed, and the build log notes it once. A malformed list stops the build, because every build reads it. `division.json` is steward-governed, so the change merges only with current steward approval.
+
+## Large sources
+
+Git output is read with a 1 GiB buffer. For a source whose graph or evidence files are larger, set `DIVISION_ONTOLOGY_GIT_MAX_BUFFER_MB` to a whole number of MiB for `build` and `check`. Output beyond the buffer fails the build with a message naming the variable, rather than reporting the graph as invalid.
+
 ## Reading it

 - Check `schemaVersion` first, and refuse anything other than `1`.
````

### 17.3 `GOVERNANCE.md`

```diff
--- a/GOVERNANCE.md
+++ b/GOVERNANCE.md
@@ -34,6 +34,8 @@

 `dist/usage.json` is the division's UsageProjection: the systems, components, dependencies, deployment resources and decisions that each consenting source's knowledge graph says it uses, with the evidence lines behind each one. [The usage projection format](docs/usage-projection.md) describes it. It is a generated file, built, checked and proposed with the catalog, and never edited by hand.

+Stewards choose which graph kinds count as usage. By default they are system, component, dependency, deployment resource and decision; `usageKinds` in `division.json` replaces that list for every source, as a steward-approved change. Evidence a source's graph places outside its covered areas is left out of the projection rather than making the graph invalid, and the build log counts it.
+
 Usage is off by default. A registered source publishes its usage only when its `sources.json` entry has `"publishUsage": true`. `false`, or no key, means not published; any other value is listed as invalid consent, not published, and the build log names the source. That is a change to `sources.json`, so it merges only with current steward approval. Before the pull request is opened, the source owner confirms that its usage evidence (node labels, paths, line numbers and blob ids) may be read by everyone who can read this repository.

 A granted source's owner publishes its usage by committing `.division-usage.json`, containing `{ "schemaVersion": 1, "publishUsage": true }`, at the root of the repository's default branch. No steward approval is needed. The consent covers every division the repository is granted to, unless the file lists `divisions`: then only the divisions whose namespaces it names. Other keys, such as a note, are reported in the build log and do not change the answer. A file that does not give a clear yes or no is listed as invalid consent, and the build log says why. Setting `publishUsage` to `false`, or deleting the file, withdraws it from the next sync; earlier projections stay in each division's git history. A granted source that the catalog carries as stale keeps its last published usage, marked stale.
```

### 17.4 `README.md`

````diff
--- a/README.md
+++ b/README.md
@@ -70,7 +70,7 @@
 npm run check
 ```

-`build` writes the three files in `dist/` after all sources and links validate. `check` compares them against the current source commits without writing. A failed build leaves the previous complete catalog in place. With no sources registered, both commands use only the shared core and need no source checkouts. After registration, pass `--checkout owner/repo=/absolute/path` to both commands for each source you want to read locally; otherwise they clone the configured sources with your existing Git credentials. A local checkout must be clean and have an `origin` matching its configured source URL. The ontology is read directly from the recorded commit.
+`build` writes the generated files in `dist/` after all sources and links validate. `check` compares them against the current source commits without writing. A failed build leaves the previous complete catalog in place. With no sources registered, both commands use only the shared core and need no source checkouts. After registration, pass `--checkout owner/repo=/absolute/path` to both commands for each source you want to read locally; otherwise they clone the configured sources with your existing Git credentials. A local checkout must be clean and have an `origin` matching its configured source URL. The ontology is read directly from the recorded commit. For a source whose knowledge graph files exceed 1 GiB, set `DIVISION_ONTOLOGY_GIT_MAX_BUFFER_MB` to a larger whole number of MiB.

 ## C4 impact pilot

````

Commit: `docs: describe usage kinds, coverage filtering and large sources`

**I4 boundary:** run `npm test`, push, and wait for CI to go green. Tick the build criteria on #446, open the build pull request that closes #446, and post the handoff to the user phase on #441. Then stop.
