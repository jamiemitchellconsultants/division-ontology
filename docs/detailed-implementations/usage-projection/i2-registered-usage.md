# I2. Registered sources publish usage: detailed implementation plan

**Inputs:**
- [Behaviours](../../features/usage-projection/02-behaviours.md). Delivered here: B2, B3, B4, B6, B7, B8, B9, B10, B11, B12, B15 and B16. Quality attributes respected: Q3, Q4, Q5 and Q6.
- [Architecture](../../features/usage-projection/03-architecture.md). ADRs [0060](../../adr/0060-publish-usage-as-a-closed-versioned-dist-usage-json.md), [0061](../../adr/0061-record-usage-consent-in-sources-json-or-a-granted-sources-own-file.md) and [0062](../../adr/0062-project-usage-from-each-open-checkout-with-the-c4-graph-loader.md).
- [Task overview](../../superpowers/plans/usage-projection/plan.md): read its Global constraints first.
- [I1](i1-skeleton.md) is done: `dist/usage.json` is written, checked and governed.

**Branch:** `feature/usage-projection/dev-build`. **Start:** the I1 handoff is posted on #441 and CI is green.

**Every task:**
1. Write the test file shown, and run it with `node --test <file>` to see it fail.
2. Write the code, and run `npm test` to see everything pass. Where `dotnet` is not installed, run `node --test test/*.test.mjs` instead; only the C4 and impact tests that need the .NET engine may fail, and they fail the same way on `main`.
3. Review the staged diff with `git diff --cached` and `git diff --cached --check`.
4. Commit with the message given, then push.

Never stage `dist/`. A `diff` block shows the change to an existing file: apply the lines marked `+` and `-` where the unchanged lines around them show.

What is deployable at the end: a registered source whose `sources.json` entry has `"publishUsage": true` publishes the usage records of its source graph; every other source is listed with a status and a reason code, and no graph problem fails the build.

---

## Task 5: Evidence line counts and large graph files in the C4 graph loader (B6, Q1)

The loader already reads each evidence file once to verify its blob id and line range. It now also keeps each evidence file's line count, by the Ontology Kit's definition, in a new `lineCounts` map on the loaded graph, keyed by path.

**Plan finding, for review.** ADR 0062 rule 5 says each evidence entry gains a `lineCount` field and that C4 and impact callers ignore it. They do not: `src/c4/impact-input.mjs` passes the evidence entries to the .NET impact engine as they are, so a new field would change the engine's input and its expected bytes (`test/impact-input.test.mjs` fails). The line count therefore sits beside the evidence, in `graph.lineCounts`, computed in the same place and by the same rule. The ADR's intent is unchanged; only where the number is kept differs.

Two loader defects surfaced while measuring Q1 are fixed here too. Git output was read with Node's default 1 MiB buffer, so a graph file of a reference-size source could not be read at all. And the Turtle file was read inside the parse guard, so that git failure was reported as invalid Turtle, which the projector would have published as `graph-invalid` instead of failing the build (ADR 0062 rule 3).

The fixture module written here is used by every later task. `usageGraphFiles()` returns the files of one source whose schema 2 graph exercises every usage rule in one place; the comment on it lists which assertions are included and which are left out.

### 5.1 `test/fixtures/usage/source-graph.mjs`

```js
// Writes Ontology Kit schema 2 source graphs, with their evidence files, for usage projection tests (feature #441).
import { execFileSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import { mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';

/** The Ontology Kit schema namespace. */
export const KIT = 'https://ontology-kit.dev/schema#';
/** The namespace of the fixture graph's own IRIs. */
export const G = 'https://example.test/booking/graph#';
/** Text that appears only in graph comments and evidence files, never in a projection (Q3). */
export const SECRET_DEFINITION = 'Q3-DEFINITION-the-orders-api-takes-payment';
/** Text that appears only inside evidence files, never in a projection (Q3). */
export const SECRET_CONTENT = 'Q3-FILE-CONTENT-const-secretRate';

/**
 * The git blob id of a file's bytes.
 * @param {string} text The file content, written as UTF-8.
 * @returns {string} The 40-character SHA-1 blob id.
 */
export function blobId(text) {
  const bytes = Buffer.from(text, 'utf8');
  return createHash('sha1').update(`blob ${bytes.length}\0`).update(bytes).digest('hex');
}

/**
 * The Ontology Kit line count: LF bytes, plus one when the file is non-empty and does not end in LF.
 * @param {string} text The file content.
 * @returns {number} The line count.
 */
export function kitLineCount(text) {
  const newlines = text.split('\n').length - 1;
  return newlines + (text.length > 0 && !text.endsWith('\n') ? 1 : 0);
}

const FILES = {
  'src/orders-api.ts': `export const api = 'orders';\n// ${SECRET_CONTENT}\nexport const db = 'pg';\nexport function start() {}\n`,
  'src/symbols.ts': 'export function placeOrder() { return charge(); }\nexport function charge() {}\n',
  'src/no-final-newline.ts': 'export const one = 1;\nexport const two = 2;',
  'docs/adr/0001-use-postgresql.md': '# Use PostgreSQL\n\nAccepted.\n',
  'docs/adr/0002-try-a-queue.md': '# Try a queue\n\nProposed.\n',
  'vendor/lib.ts': 'export const vendored = true;\n',
};

const config = {
  sourceGraph: {
    enabled: true,
    root: 'graph',
    evidence: { implementation: ['src/**', 'vendor/**'], 'selected-document': ['docs/adr/**'] },
  },
};

const evidence = (name, path, startLine, endLine, role) => [
  `:${name} a kit:GraphEvidence ; kit:path ${JSON.stringify(path)} ; kit:startLine ${startLine} ; kit:endLine ${endLine} ;`,
  `  kit:blobId "${blobId(FILES[path])}" ; kit:role kit:role-${role} .`,
].join('\n');
const node = (name, kind, label, extra = '') => `:${name} a kit:GraphNode ; kit:kind kit:${kind} ; rdfs:label ${JSON.stringify(label)} ; rdfs:comment "${SECRET_DEFINITION}"${extra} .`;
const assertion = (name, subject, relationship, object, basis, evidenceNames) =>
  `:${name} a kit:GraphAssertion ; kit:subject :${subject} ; kit:relationship ${relationship} ; kit:object :${object} ; kit:basis kit:${basis} ; kit:evidence ${evidenceNames.map((e) => ':' + e).join(', ')} .`;

/**
 * The files of a source whose schema 2 graph covers every usage behaviour in one place.
 * Included: a-depends (B2), a-implements (B3), a-own-relationship (B4, two evidence entries), decisions adr-1 and adr-2 (B10).
 * Left out: a-depends-inferred and a-only-inferred (inferred), a-calls (no usage kind).
 * @param {{conceptIri?: string, uncoveredEvidence?: boolean}} [options] conceptIri is what orders-api denotes;
 *   uncoveredEvidence adds evidence in an excluded area, which makes the graph invalid (B7).
 * @returns {Record<string, string>} Repository paths and their text, ready for commitSource.
 */
export function usageGraphFiles({ conceptIri = 'https://example.test/example-booking#Thing', uncoveredEvidence = false } = {}) {
  const turtle = [
    `@prefix : <${G}> . @prefix kit: <${KIT}> . @prefix rdfs: <http://www.w3.org/2000/01/rdf-schema#> .`,
    ':manifest a kit:SourceKnowledgeGraph ; kit:schemaVersion 2 .',
    ':covered a kit:GraphCoverage ; kit:pathSelector "**" ; kit:priority 0 ; kit:status kit:covered .',
    ':vendored a kit:GraphCoverage ; kit:pathSelector "vendor/**" ; kit:priority 1 ; kit:status kit:excluded ; kit:reason "third-party code" .',
    evidence('e-api', 'src/orders-api.ts', 1, 2, 'implementation'),
    evidence('e-api-db', 'src/orders-api.ts', 3, 3, 'implementation'),
    evidence('e-symbols', 'src/symbols.ts', 1, 1, 'implementation'),
    evidence('e-last-line', 'src/no-final-newline.ts', 2, 2, 'implementation'),
    evidence('e-adr-1', 'docs/adr/0001-use-postgresql.md', 1, 3, 'selected-document'),
    evidence('e-adr-2', 'docs/adr/0002-try-a-queue.md', 1, 3, 'selected-document'),
    ...(uncoveredEvidence ? [evidence('e-vendor', 'vendor/lib.ts', 1, 1, 'implementation')] : []),
    node('orders-api', 'component', 'orders-api', ` ; kit:denotes <${conceptIri}>`),
    node('pg', 'dependency', 'pg'),
    node('orders-file', 'source-file', 'orders.ts'),
    node('place-order', 'source-symbol', 'placeOrder'),
    node('charge', 'source-symbol', 'charge'),
    node('adr-1', 'decision', 'Use PostgreSQL', ' ; kit:designStatus kit:accepted ; kit:evidence :e-adr-1'),
    node('adr-2', 'decision', 'Try a queue', ' ; kit:designStatus kit:proposed ; kit:evidence :e-adr-2'),
    assertion('a-depends', 'orders-api', 'kit:depends-on', 'pg', 'direct', ['e-api']),
    assertion('a-depends-inferred', 'orders-api', 'kit:depends-on', 'pg', 'inferred', ['e-api']),
    assertion('a-only-inferred', 'pg', 'kit:supports', 'orders-api', 'inferred', ['e-api']),
    assertion('a-implements', 'orders-file', 'kit:implements', 'orders-api', 'direct', ['e-last-line']),
    assertion('a-calls', 'place-order', 'kit:calls', 'charge', 'direct', ['e-symbols']),
    assertion('a-own-relationship', 'orders-api', '<https://example.test/booking/relationships#reads-from>', 'pg', 'direct',
      uncoveredEvidence ? ['e-api-db', 'e-api', 'e-vendor'] : ['e-api-db', 'e-api']),
    '',
  ].join('\n');
  return { ...FILES, 'ontology.config.json': `${JSON.stringify(config, null, 2)}\n`, 'graph/graph.ttl': turtle };
}

const git = (cwd, ...args) => execFileSync('git', args, { cwd, encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] }).trim();

/**
 * Creates a throwaway git repository holding the given files in one commit.
 * @param {Record<string, string>} files Repository paths and their text.
 * @returns {{dir: string, commit: string, cleanup: () => void}} The checkout, its commit and a remover.
 */
export function createGraphSource(files) {
  const dir = mkdtempSync(join(tmpdir(), 'usage-source-'));
  git(dir, 'init', '-q', '-b', 'main');
  for (const [path, text] of Object.entries(files)) {
    mkdirSync(dirname(join(dir, path)), { recursive: true });
    writeFileSync(join(dir, path), text);
  }
  git(dir, 'add', '-A');
  git(dir, '-c', 'user.name=Test', '-c', 'user.email=test@example.invalid', 'commit', '-q', '--allow-empty', '-m', 'graph');
  return { dir, commit: git(dir, 'rev-parse', 'HEAD'), cleanup: () => rmSync(dir, { recursive: true, force: true }) };
}
```

### 5.2 `test/usage-line-count.test.mjs`

```js
import test from 'node:test';
import assert from 'node:assert/strict';
import { loadSourceGraph } from '../src/c4/graph.mjs';
import { createGraphSource, kitLineCount, usageGraphFiles } from './fixtures/usage/source-graph.mjs';

const configOf = (files) => JSON.parse(files['ontology.config.json']);

test('kitLineCount follows the Ontology Kit definition', () => {
  assert.equal(kitLineCount(''), 0);
  assert.equal(kitLineCount('a'), 1);
  assert.equal(kitLineCount('a\n'), 1);
  assert.equal(kitLineCount('a\nb'), 2);
  assert.equal(kitLineCount('\n\n'), 2);
});

test('B6: the loaded graph carries the line count of every evidence file at the commit', () => {
  const files = usageGraphFiles();
  const source = createGraphSource(files);
  try {
    const graph = loadSourceGraph({ checkout: source.dir, commit: source.commit, config: configOf(files) });
    assert.equal(graph.status, 'available');
    assert.ok(graph.evidence.size > 0);
    for (const entry of graph.evidence.values()) assert.equal(graph.lineCounts.get(entry.path), kitLineCount(files[entry.path]), entry.path);
    assert.equal(graph.lineCounts.get('src/no-final-newline.ts'), 2, 'a file without a final newline counts its last line');
    assert.ok([...graph.evidence.values()].every((entry) => !('lineCount' in entry)), 'evidence entries, which the impact engine reads, are unchanged');
  } finally { source.cleanup(); }
});

test('Q1: a graph file larger than 1 MiB loads', () => {
  const files = usageGraphFiles();
  files['graph/graph.ttl'] = `# ${'x'.repeat(2 * 1024 * 1024)}\n${files['graph/graph.ttl']}`;
  const source = createGraphSource(files);
  try {
    const graph = loadSourceGraph({ checkout: source.dir, commit: source.commit, config: configOf(files) });
    assert.equal(graph.status, 'available');
  } finally { source.cleanup(); }
});
```

### 5.3 `src/c4/git.mjs`

```diff
--- a/src/c4/git.mjs
+++ b/src/c4/git.mjs
@@ -3,7 +3,9 @@
 import {realpathSync} from 'node:fs';

 const sha = /^[0-9a-f]{40}$/;
-function run(root, args) { return execFileSync('git', args, {cwd:root, encoding:'utf8', stdio:['ignore','pipe','pipe']}); }
+// Graph files of a reference-size source exceed the 1 MiB default buffer (feature #441, Q1).
+const MAX_BUFFER = 256 * 1024 * 1024;
+function run(root, args) { return execFileSync('git', args, {cwd:root, encoding:'utf8', stdio:['ignore','pipe','pipe'], maxBuffer:MAX_BUFFER}); }
 function commitOk(root, commit) {
   if (!sha.test(commit)) throw new Error('invalid commit');
   try { run(root,['cat-file','-e',`${commit}^{commit}`]); } catch { throw new Error(`unavailable commit ${commit}`); }
```

### 5.4 `src/c4/graph.mjs`

```diff
--- a/src/c4/graph.mjs
+++ b/src/c4/graph.mjs
@@ -30,7 +30,8 @@
   const files=entries.filter(f=>f.endsWith('.ttl') && !f.endsWith('/graph-schema.ttl'));
   if(!files.length) throw new Error('present source graph has no Turtle data');
   const store=new Store();
-  for(const file of files) {try {store.addQuads(new Parser().parse(readAtCommit(checkout,commit,file)));} catch(e) {throw new Error(`invalid Turtle in ${file}: ${e.message}`);} }
+  // Read outside the parse guard, so a git failure is never reported as invalid Turtle (feature #441, ADR 0062).
+  for(const file of files) {const text=readAtCommit(checkout,commit,file); try {store.addQuads(new Parser().parse(text));} catch(e) {throw new Error(`invalid Turtle in ${file}: ${e.message}`);} }
   const objects=(subject,predicate)=>store.getObjects(n(subject),n(predicate),null);
   const one=(subject,predicate,type,optional=false)=>{const values=objects(subject,predicate); if(optional && !values.length) return undefined; if(values.length!==1 || values[0].termType!==type) throw new Error(`invalid ${predicate} on ${subject}`); return values[0].value;};
   const resources=type=>store.getSubjects(n(RDF+'type'),n(K+type),null).map(x=>{if(x.termType!=='NamedNode') throw new Error('graph resource must have named IRI'); return x.value;});
@@ -57,7 +58,9 @@
     if(!['covered','unknown','excluded'].includes(status) || !Number.isSafeInteger(priority) || (status!=='covered'&&!reason)) throw new Error('invalid graph coverage');
     matches(selector,''); coverage.push({iri,selector,status,priority,reason});
   }
-  const graph={status:'available',schemaVersion,nodes,assertions,evidence,coverage};
+  // Line counts are kept by path, beside the evidence, so the impact engine's evidence input is unchanged (feature #441).
+  const lineCounts=new Map();
+  const graph={status:'available',schemaVersion,nodes,assertions,evidence,coverage,lineCounts};
   // Many evidence records cite the same file; read each path once per load of this pinned commit.
   const reads=new Map();
   const readOnce=path=>{if(!reads.has(path)) reads.set(path,readAtCommit(checkout,commit,path)); return reads.get(path);};
@@ -70,11 +73,13 @@
     if(content===null) throw new Error('evidence path missing');
     const bytes=Buffer.from(content), actual=createHash('sha1').update(`blob ${bytes.length}\0`).update(bytes).digest('hex');
     if(actual!==blobId) throw new Error('evidence blob mismatch');
-    const lineCount=content.endsWith('\n')?content.split('\n').length-1:content.split('\n').length;
+    // The Ontology Kit's line count: LF bytes, plus one when a non-empty file does not end in LF (ADR 0060).
+    const lineCount=content.split('\n').length-1+(content.length>0&&!content.endsWith('\n')?1:0);
     if(!Number.isSafeInteger(startLine)||!Number.isSafeInteger(endLine)||startLine<1||endLine<startLine||endLine>lineCount) throw new Error('invalid evidence line range');
     if(!Array.isArray(cfg.evidence?.[role]) || !cfg.evidence[role].some(selector=>matches(selector,path))) throw new Error(`evidence role selector mismatch on ${iri}: ${roleIri}`);
     if(coverageFor(graph,path).status!=='covered') throw new Error('evidence path is not covered');
     evidence.set(iri,{iri,path,startLine,endLine,blobId,role});
+    lineCounts.set(path,lineCount);
   }
   for (const iri of resources('GraphNode')) {
     const kind = one(iri, K + 'kind', 'NamedNode');
```

Commit: `feat: record evidence line counts in the graph loader`

---

## Task 6: Project a consenting source's graph (B2, B3, B4, B6, B7, B8, B9, B10, B11, B15, Q3, Q4)

`projectSourceUsage` returns one source's Usage. Without consent it returns `not-published` without touching the checkout (B11). With consent it keeps direct assertions whose subject or object has a usage kind, and every decision node, with only their covered evidence; it counts each left-out assertion under the first reason that applies, in the order inferred, no usage kind, no covered evidence (B9); and it lists exactly the nodes the records name. Values are the graph's IRIs and labels; nothing else from the graph or the files is copied (B15). Ordering is left to `assembleProjection`.

In this task `readGraph` lets every loader error through. Task 7 maps them to statuses.

### 6.1 `test/usage-projector.test.mjs`

```js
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

test('registeredConsent: only the JSON value true gives consent', () => {
  assert.deepEqual(registeredConsent({ publishUsage: true }), { ok: true });
  for (const value of [undefined, false, 'true', 'yes', 1, null, {}]) {
    assert.deepEqual(registeredConsent({ publishUsage: value }), { ok: false, reason: 'consent-absent' }, String(value));
  }
  assert.deepEqual(registeredConsent({}), { ok: false, reason: 'consent-absent' });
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
```

### 6.2 `src/usage.mjs`

```js
// Usage projection for one source (feature #441, ADRs 0061 and 0062).
import { coverageFor, loadSourceGraph } from './c4/graph.mjs';
import { readAtCommit } from './c4/git.mjs';
import { KIT, USAGE_KINDS, notPublished } from './usage-format.mjs';

const DECISION = KIT + 'decision';
const usageKinds = new Set(USAGE_KINDS);

/**
 * A registered source's consent: only the JSON value true in its sources.json entry gives it.
 * @param {object} source The raw sources.json entry.
 * @returns {{ok: true} | {ok: false, reason: 'consent-absent'}} The consent.
 */
export function registeredConsent(source) {
  return source?.publishUsage === true ? { ok: true } : { ok: false, reason: 'consent-absent' };
}

// Task 7 replaces this with status mapping for unavailable and invalid graphs.
function readGraph(checkout, commit) {
  const raw = readAtCommit(checkout, commit, 'ontology.config.json');
  return { graph: loadSourceGraph({ checkout, commit, config: raw === null ? {} : JSON.parse(raw) }) };
}

function coveredEvidence(graph, evidenceIris) {
  return evidenceIris
    .map((iri) => graph.evidence.get(iri))
    .filter((entry) => coverageFor(graph, entry.path).status === 'covered')
    .map(({ path, startLine, endLine, blobId, role }) => ({ path, startLine, endLine, blobId, lineCount: graph.lineCounts.get(path), role }));
}

/**
 * Projects one source's usage from its source graph, inside the open checkout (ADR 0062).
 * @param {{checkout: string, commit: string, consent: {ok: boolean, reason?: string}, log?: (line: string) => void}} input
 *   The verified checkout, the commit the catalog reads, the source's consent and a build log writer.
 * @returns {{status: string, reason: string|null, leftOut: object|null, nodes: object[], records: object[]}} The Usage.
 * @throws {Error} When the graph cannot be read; Task 7 turns content failures into a status.
 */
export function projectSourceUsage({ checkout, commit, consent, log = () => {} }) {
  if (!consent.ok) return notPublished(consent.reason);
  const { graph } = readGraph(checkout, commit);
  const leftOut = { inferred: 0, noUsageKind: 0, noCoveredEvidence: 0 };
  const records = [];
  const named = new Set();
  for (const assertion of graph.assertions.values()) {
    if (assertion.basis !== 'direct') { leftOut.inferred++; continue; }
    const kinds = [graph.nodes.get(assertion.subject).kind, graph.nodes.get(assertion.object).kind];
    if (!kinds.some((kind) => usageKinds.has(kind))) { leftOut.noUsageKind++; continue; }
    const evidence = coveredEvidence(graph, assertion.evidenceIris);
    if (!evidence.length) { leftOut.noCoveredEvidence++; continue; }
    records.push({ type: 'assertion', id: assertion.iri, subject: assertion.subject, relationship: assertion.relationship, object: assertion.object, basis: 'direct', evidence });
    named.add(assertion.subject).add(assertion.object);
  }
  for (const node of graph.nodes.values()) {
    if (node.kind !== DECISION) continue;
    const evidence = coveredEvidence(graph, node.evidenceIris ?? []);
    if (!evidence.length) continue;
    records.push({ type: 'decision', id: node.iri, evidence });
    named.add(node.iri);
  }
  const nodes = [...named].map((iri) => {
    const node = graph.nodes.get(iri);
    return { iri, label: node.label, kind: node.kind, denotes: node.denotes ?? null, designStatus: node.designStatus ?? null };
  });
  return { status: 'available', reason: null, leftOut, nodes, records };
}
```

Commit: `feat: project usage records from a source graph`

---

## Task 7: Unavailable, invalid and infrastructure failures (B15, B16)

The loader's `status: 'unavailable'` becomes `unavailable` with `graph-not-enabled` or `graph-absent`. A thrown loader error, or an unreadable `ontology.config.json`, becomes `invalid` with `graph-invalid`; the message goes to the build log only, never into the projection (B15). An error from git itself (a child process failure, which carries `status` and `stderr`, or the C4 git helper's `unavailable commit` and `invalid commit`) is an `InfrastructureError` and fails the build, so a temporary fault never replaces a published status (ADR 0062 rule 3, review focus 2).

### 7.1 `test/usage-status.test.mjs`

```js
import test from 'node:test';
import assert from 'node:assert/strict';
import { projectSourceUsage } from '../src/usage.mjs';
import { InfrastructureError } from '../src/errors.mjs';
import { createGraphSource, usageGraphFiles } from './fixtures/usage/source-graph.mjs';

const consent = { ok: true };

function project(files) {
  const source = createGraphSource(files);
  const lines = [];
  try {
    return { usage: projectSourceUsage({ checkout: source.dir, commit: source.commit, consent, log: (line) => lines.push(line) }), lines };
  } finally { source.cleanup(); }
}

const withConfig = (sourceGraph) => ({ ...usageGraphFiles(), 'ontology.config.json': JSON.stringify({ sourceGraph }) });
const empty = (status, reason) => ({ status, reason, leftOut: null, nodes: [], records: [] });

test('B16: a source graph that is not enabled is unavailable', () => {
  assert.deepEqual(project(withConfig({ enabled: false })).usage, empty('unavailable', 'graph-not-enabled'));
});

test('B16: a source with no ontology.config.json is unavailable', () => {
  const files = usageGraphFiles();
  delete files['ontology.config.json'];
  assert.deepEqual(project(files).usage, empty('unavailable', 'graph-not-enabled'));
});

test('B16: an enabled graph that is absent at the commit is unavailable', () => {
  const files = usageGraphFiles();
  delete files['graph/graph.ttl'];
  assert.deepEqual(project(files).usage, empty('unavailable', 'graph-absent'));
});

const invalidCases = {
  'invalid Turtle': () => ({ ...usageGraphFiles(), 'graph/graph.ttl': '@prefix : <x> . this is not turtle' }),
  'invalid ontology.config.json': () => ({ ...usageGraphFiles(), 'ontology.config.json': '{ not json' }),
  'an evidence blob that does not match its file': () => ({ ...usageGraphFiles(), 'src/symbols.ts': 'changed after the graph was written\n' }),
  'evidence outside covered areas (B7)': () => usageGraphFiles({ uncoveredEvidence: true }),
};
for (const [name, files] of Object.entries(invalidCases)) {
  test(`B16, B15: ${name} is invalid, with the message only in the log`, () => {
    const { usage, lines } = project(files());
    assert.deepEqual(usage, empty('invalid', 'graph-invalid'));
    assert.equal(lines.length, 1);
    assert.match(lines[0], /^graph-invalid: \S/);
  });
}

test('ADR 0062: a commit git cannot read is an infrastructure failure, not a status', () => {
  const source = createGraphSource(usageGraphFiles());
  try {
    assert.throws(() => projectSourceUsage({ checkout: source.dir, commit: '0'.repeat(40), consent }),
      (error) => error instanceof InfrastructureError && /unavailable commit/.test(error.message));
  } finally { source.cleanup(); }
});
```

### 7.2 `src/usage.mjs`

```diff
--- a/src/usage.mjs
+++ b/src/usage.mjs
@@ -1,10 +1,12 @@
 // Usage projection for one source (feature #441, ADRs 0061 and 0062).
 import { coverageFor, loadSourceGraph } from './c4/graph.mjs';
 import { readAtCommit } from './c4/git.mjs';
+import { InfrastructureError } from './errors.mjs';
 import { KIT, USAGE_KINDS, notPublished } from './usage-format.mjs';

 const DECISION = KIT + 'decision';
 const usageKinds = new Set(USAGE_KINDS);
+const GIT_COMMIT_FAILURE = /^(?:unavailable|invalid) commit\b/;

 /**
  * A registered source's consent: only the JSON value true in its sources.json entry gives it.
@@ -15,10 +17,36 @@
   return source?.publishUsage === true ? { ok: true } : { ok: false, reason: 'consent-absent' };
 }

-// Task 7 replaces this with status mapping for unavailable and invalid graphs.
-function readGraph(checkout, commit) {
-  const raw = readAtCommit(checkout, commit, 'ontology.config.json');
-  return { graph: loadSourceGraph({ checkout, commit, config: raw === null ? {} : JSON.parse(raw) }) };
+const isInfrastructure = (error) => error instanceof InfrastructureError
+  || (error && typeof error === 'object' && 'status' in error && 'stderr' in error)
+  || GIT_COMMIT_FAILURE.test(error?.message ?? '');
+
+const unavailable = (reason) => ({ status: 'unavailable', reason, leftOut: null, nodes: [], records: [] });
+
+function invalid(log, message) {
+  log(`graph-invalid: ${message}`);
+  return { status: 'invalid', reason: 'graph-invalid', leftOut: null, nodes: [], records: [] };
+}
+
+function readGraph(checkout, commit, log) {
+  let config;
+  try {
+    const raw = readAtCommit(checkout, commit, 'ontology.config.json');
+    config = raw === null ? {} : JSON.parse(raw);
+  } catch (error) {
+    if (isInfrastructure(error)) throw new InfrastructureError(error.message, { cause: error });
+    return { failure: invalid(log, `ontology.config.json: ${error.message}`) };
+  }
+  try {
+    const graph = loadSourceGraph({ checkout, commit, config });
+    if (graph.status === 'unavailable') {
+      return { failure: unavailable(graph.reason === 'Source graph not enabled' ? 'graph-not-enabled' : 'graph-absent') };
+    }
+    return { graph };
+  } catch (error) {
+    if (isInfrastructure(error)) throw new InfrastructureError(error.message, { cause: error });
+    return { failure: invalid(log, error.message) };
+  }
 }

 function coveredEvidence(graph, evidenceIris) {
@@ -33,11 +61,12 @@
  * @param {{checkout: string, commit: string, consent: {ok: boolean, reason?: string}, log?: (line: string) => void}} input
  *   The verified checkout, the commit the catalog reads, the source's consent and a build log writer.
  * @returns {{status: string, reason: string|null, leftOut: object|null, nodes: object[], records: object[]}} The Usage.
- * @throws {Error} When the graph cannot be read; Task 7 turns content failures into a status.
+ * @throws {InfrastructureError} When git or the file system fails, so the build stops instead of publishing a wrong status.
  */
 export function projectSourceUsage({ checkout, commit, consent, log = () => {} }) {
   if (!consent.ok) return notPublished(consent.reason);
-  const { graph } = readGraph(checkout, commit);
+  const { graph, failure } = readGraph(checkout, commit, log);
+  if (failure) return failure;
   const leftOut = { inferred: 0, noUsageKind: 0, noCoveredEvidence: 0 };
   const records = [];
   const named = new Set();
```

Commit: `feat: report unavailable and invalid source graphs`

---

## Task 8: Registered consent in the build (B2, B11, B12, B16, B17)

The build projects each registered source inside the checkout it already opens for the ontology, so no source is cloned twice. Only `"publishUsage": true` gives consent; `loadSources` is not changed and never fails on the field (ADR 0061). Loader messages go to `options.log`, which defaults to standard error with the `division ontology:` prefix. The fixture division learns to write extra fields on a registered source's entry and to pass a log writer.

### 8.1 `test/fixtures/onboarding/fixture-division.mjs`

```diff
--- a/test/fixtures/onboarding/fixture-division.mjs
+++ b/test/fixtures/onboarding/fixture-division.mjs
@@ -28,7 +28,7 @@
   const clones = [];
   const repos = new Map();
   const granted = new Set();
-  const registered = new Set();
+  const registered = new Map();
   let selection = 'selected';
   let listingFailure = null;

@@ -36,9 +36,10 @@
   put(join(root, 'links/.gitkeep'), '');
   put(join(root, 'division.json'), JSON.stringify({ namespace: coreNamespace, stewards: ['steward-one'] }));
   const writeManifest = () => put(join(root, 'sources.json'), JSON.stringify({
-    sources: [...registered].sort().map((id) => {
+    sources: [...registered.keys()].sort().map((id) => {
       const repo = repos.get(id);
-      return { id, url: repo.dir, ref: repo.branch, ontologyPath: 'docs/ontology.ttl', namespace: repo.namespace };
+      const extra = registered.get(id);
+      return { id, url: repo.dir, ref: repo.branch, ontologyPath: 'docs/ontology.ttl', namespace: repo.namespace, ...extra };
     }),
   }));
   writeManifest();
@@ -76,15 +77,16 @@
       return commitAll(dir);
     },
     head: (id) => git(repos.get(id).dir, 'rev-parse', 'HEAD'),
-    register(id) { registered.add(id); writeManifest(); },
+    // extra fields, such as { publishUsage: true }, are written on the sources.json entry as given.
+    register(id, extra = {}) { registered.set(id, extra); writeManifest(); },
     grant(id) { granted.add(id); },
     revoke(id) { granted.delete(id); },
     setSelection(value) { selection = value; },
     failListing(message) { listingFailure = message; },
     urlFor: (id) => repos.get(id).dir,
     overrides: () => new Map([...repos].map(([id, { dir }]) => [id, dir])),
-    checkoutArgs: () => [...new Set([...registered, ...granted])].sort().flatMap((id) => ['--checkout', `${id}=${repos.get(id).dir}`]),
-    run: (command, { root: target = root } = {}) => runCli([command, ...division.checkoutArgs()], { root: target, grantProvider: provider, urlFor: division.urlFor }),
+    checkoutArgs: () => [...new Set([...registered.keys(), ...granted])].sort().flatMap((id) => ['--checkout', `${id}=${repos.get(id).dir}`]),
+    run: (command, { root: target = root, log } = {}) => runCli([command, ...division.checkoutArgs()], { root: target, grantProvider: provider, urlFor: division.urlFor, log }),
     cloneRoot() {
       const copy = mkdtempSync(join(tmpdir(), 'division-onboarding-clone-'));
       cpSync(root, copy, { recursive: true });
```

### 8.2 `test/usage-registered.test.mjs`

```js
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

test('B11: a registered source without publishUsage is not published and its graph is not read', async () => {
  const { division, entry, lines } = await build({ extra: {}, files: usageGraphFiles({ uncoveredEvidence: true }) });
  try {
    assert.deepEqual({ status: entry.status, reason: entry.reason, records: entry.records }, { status: 'not-published', reason: 'consent-absent', records: [] });
    assert.deepEqual(lines, [], 'the invalid graph was never loaded');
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

test('B16: an invalid graph does not fail the build; the source is listed invalid and the catalog is published', async () => {
  const { division, entry, lines } = await build({ extra: { publishUsage: true }, files: usageGraphFiles({ uncoveredEvidence: true }) });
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
```

### 8.3 `src/cli.mjs`

```diff
--- a/src/cli.mjs
+++ b/src/cli.mjs
@@ -14,6 +14,7 @@
 import { checkRelationships, formatProblem } from './relationships.mjs';
 import { readAtCommit } from './c4/git.mjs';
 import { USAGE_FILE, notPublished, renderUsage } from './usage-format.mjs';
+import { projectSourceUsage, registeredConsent } from './usage.mjs';

 const relationshipsUsage = 'usage: node src/cli.mjs relationships check [--base <ref>]';

@@ -66,6 +67,7 @@
   const configuredSources = loadSources(join(root, 'sources.json'));
   const registeredIds = new Set(configuredSources.map((source) => source.id));
   const published = readPublishedState(root);
+  const log = options.log ?? ((line) => console.error(`division ontology: ${line}`));
   const grantProvider = 'grantProvider' in options ? options.grantProvider : defaultProvider(env);
   if (!grantProvider && [...published.keys()].some((id) => !registeredIds.has(id))) {
     throw new Error('the committed catalog holds granted sources but no source-read App is configured');
@@ -81,7 +83,8 @@
     const resolved = resolveSource(source, overrides);
     try {
       sources.push({ id: source.id, namespace: source.namespace, commit: resolved.commit, quads: readSourceOntology(source, resolved.directory, resolved.commit) });
-      usageEntries.push({ id: source.id, origin: 'registered', url: source.url, commit: resolved.commit, stale: false, usage: notPublished() });
+      const usage = projectSourceUsage({ checkout: resolved.directory, commit: resolved.commit, consent: registeredConsent(source), log: (line) => log(`${source.id}: ${line}`) });
+      usageEntries.push({ id: source.id, origin: 'registered', url: source.url, commit: resolved.commit, stale: false, usage });
       if (source.linksPath) {
         const sourceLinks = loadLinks(join(root, source.linksPath));
         if (sourceLinks.some((link) => link.source !== source.id)) throw new Error(`${source.linksPath}: source does not match ${source.id}`);
```

Commit: `feat: publish registered sources' usage with consent`

---

## Task 9: Document registered consent (B11, B12)

Agents and stewards learn that usage is off by default, that `"publishUsage": true` is a steward-reviewed change to `sources.json`, and that the source owner confirms first, in the visibility terms already used for ontologies (ADR 0061, ADR 0058).

### 9.1 `test/usage-consent-docs.test.mjs`

```js
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';

const read = (path) => readFileSync(new URL(`../${path}`, import.meta.url), 'utf8');

test('B11, B12: governance, README, agent instructions and the format describe registered consent', () => {
  const governance = read('GOVERNANCE.md');
  assert.match(governance, /^## Usage$/m);
  assert.match(governance, /"publishUsage": true/);
  assert.match(governance, /off by default/);
  assert.match(governance, /current steward approval/);
  assert.match(read('README.md'), /dist\/usage\.json/);
  assert.match(read('AGENTS.md'), /"publishUsage": true[\s\S]*source owner's confirmation/);
  assert.match(read('docs/agents-start-here.md'), /usage-projection\.md/);
  assert.match(read('docs/usage-projection.md'), /^## Consent$/m);
});
```

### 9.2 `GOVERNANCE.md`

```diff
--- a/GOVERNANCE.md
+++ b/GOVERNANCE.md
@@ -29,3 +29,9 @@
 Build and check against clean source checkouts. Authored changes to the core, source list, links or policy need a reviewed PR. A scheduled or manually triggered sync proposes `dist/` in a separate generated-only PR. It merges automatically only after a trusted fresh build matches every output file and existing linked concepts retain their meaning-bearing statements. Changes to linked concepts wait for current division steward approval. If a source fails to build, the last published catalog remains intact and the sync run fails for investigation.

 The catalog records source commits so readers can judge freshness. The catalog publishes every concept and description of each registered or granted source to everyone who can read this repository, which is everyone when the repository is public. A private source may join only when its owner accepts that its ontology becomes readable by everyone who can read this repository. New private sources need an administrator to expand the reader App installation; source registration never gives the agent repository access by itself.
+
+## Usage
+
+`dist/usage.json` is the division's UsageProjection: the systems, components, dependencies, deployment resources and decisions that each consenting source's knowledge graph says it uses, with the evidence lines behind each one. [The usage projection format](docs/usage-projection.md) describes it. It is a generated file, built, checked and proposed with the catalog, and never edited by hand.
+
+Usage is off by default. A registered source publishes its usage only when its `sources.json` entry has `"publishUsage": true`; any other value means not published. That is a change to `sources.json`, so it merges only with current steward approval. Before the pull request is opened, the source owner confirms that its usage evidence (node labels, paths, line numbers and blob ids) may be read by everyone who can read this repository.
```

### 9.3 `README.md`

```diff
--- a/README.md
+++ b/README.md
@@ -138,3 +138,5 @@
 The division build validates the shared core and produces a combined catalog. Source repositories remain authoritative for their own ontologies. Making participating repositories’ ontology checkers consume a pinned division-core snapshot needs a later Ontology Kit integration; division validation currently runs here when this catalog is built.

 CI runs the code tests without cross-repository credentials. The scheduled sync uses a GitHub App to read private sources. Until the [App and branch-rule setup](docs/automation-setup.md) is complete, catalog refreshes remain manual and the existing owner review applies. The catalog includes every concept and description from each registered source, and everyone who can read this repository can read it. Registering a private repository makes its ontology readable by everyone who can read this repository, so register only sources whose owners accept that.
+
+The build also writes `dist/usage.json`, the usage evidence of the sources that opt in to publishing it. Usage is off by default; see [the usage projection format](docs/usage-projection.md).
```

### 9.4 `AGENTS.md`

```diff
--- a/AGENTS.md
+++ b/AGENTS.md
@@ -45,6 +45,8 @@

 Registering or granting a source publishes all of its concepts and descriptions in `dist/` to everyone who can read this repository. Before onboarding a private repository, check this repository's visibility with `gh repo view <this repository's owner/name> --json visibility`. If it is private, get the source owner's confirmation that its ontology may be read by everyone with read access to this repository; if it is public, get their confirmation that its ontology may be public. Stop if you don't have it.

+Usage evidence is a separate consent. Set `"publishUsage": true` on a registered source's `sources.json` entry only with the source owner's confirmation, in the same visibility terms, that its usage evidence (node labels, paths, line numbers and blob ids) may be read by everyone who can read this repository. Leave it out otherwise; usage is off by default. [The usage projection format](docs/usage-projection.md) describes what is published.
+
 For a source owner who can add repositories to the division's source-read App, the single action is a grant: write `.division-ontology.json` (`schemaVersion`, `ontologyPath`, `namespace`) at the root of the source repository's default branch, then add the repository to the source-read App. Do not edit `sources.json` for this; steward registration stays the path for linked terms and for sources that cannot be granted. A granted source cannot carry links, and its namespace must not overlap the core's or another source's.

 For an immediate sync, trigger `workflow_dispatch` on `Sync division catalog`, then report the workflow result or generated PR. A source validation or access failure needs its underlying cause fixed before retrying.
```

### 9.5 `docs/agents-start-here.md`

```diff
--- a/docs/agents-start-here.md
+++ b/docs/agents-start-here.md
@@ -94,7 +94,8 @@
 Then point the founder onward, without restating those documents here:

 - [AGENTS.md](../AGENTS.md) — ongoing agent requests (“Add `owner/repo` to division ontology”, “Join `owner/repo` to division ontology”, “Sync division ontology now”) and the repository’s review discipline.
-- [GOVERNANCE.md](../GOVERNANCE.md) — shared terms, sources, links, and publication.
+- [GOVERNANCE.md](../GOVERNANCE.md) — shared terms, sources, links, publication, and usage.
+- [The usage projection format](usage-projection.md) — `dist/usage.json`, which lists no usage until a source opts in.
 - [The automation setup](automation-setup.md) — App and branch-rule administration.
 - The workspace runbook (`docs/features/runtime-knowledge-workspace/05-runbook.md`) — only when the workspace was accepted.

```

### 9.6 `docs/usage-projection.md`

````diff
--- a/docs/usage-projection.md
+++ b/docs/usage-projection.md
@@ -145,6 +145,12 @@
 }
 ```

+## Consent
+
+Usage is off by default, and a source that has not consented is listed `not-published` without its graph being read.
+
+- **Registered source:** `"publishUsage": true` on its `sources.json` entry. Only the JSON value `true` counts. The change merges with current steward approval, after the source owner confirms that its usage evidence may be read by everyone who can read the division repository.
+
 ## Reading it

 - Check `schemaVersion` first, and refuse anything other than `1`.
````

Commit: `docs: describe usage consent for registered sources`

**I2 boundary:** run `npm test`, push, and wait for CI to go green. Post the increment handoff on #441, naming I2 done, B2–B4, B6–B12, B15 and B16, and I3 as next. Then stop.
