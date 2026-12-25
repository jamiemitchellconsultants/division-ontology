# I1. Collect and publish source graphs: detailed implementation plan

**Inputs:**
- [Behaviours](../../features/publish-full-source-graphs/02-behaviours.md). Delivered here: B1, B2, B3, B4, B5, B9, B10, B17, B18 and B19. Quality attributes respected: Q1 and Q3.
- [Architecture](../../features/publish-full-source-graphs/03-architecture.md) and ADRs [0065](../../adr/0065-collect-source-graphs-and-cited-lines-in-dist-graphs-nq.md) to [0068](../../adr/0068-retire-sources-by-a-list-in-sources-json.md).
- [Task overview](../../superpowers/plans/publish-full-source-graphs/plan.md): read its Global constraints and Review focus first.

**Branch:** `feature/publish-full-source-graphs/dev-build`. **Start:** the plan pull request is merged, and the branch is made from `origin/main`.

**What works at the end:** every build writes and checks `dist/graphs.nq`, the catalog shows each graph's status, the sync proposes graph changes and merges them automatically, and a stale source keeps its graph. Snapshots and the C4 commands still read source checkouts.

**How to read the files:** a new file is shown whole. A `diff` block shows the change to an existing file: apply the lines marked `+` and `-` where the lines around them match. Never stage `dist/`. The code below was run before this plan was written, and each task's own tests passed at that task. The full suite runs once, at the end of the increment.

In a linked worktree, `git add` can hang on this machine. If it does, export `GIT_CONFIG_COUNT=1 GIT_CONFIG_KEY_0=core.fsmonitor GIT_CONFIG_VALUE_0=false` first.

---

## Task 1: Record the earlier release's snapshot (for B12 and Q3)

Snapshots are still built from source checkouts at this commit, so this is the only time the recording can be made. It holds what a reader of the demo snapshot sees, the digest of `combined.nq`, and the usage records when every source consents. It leaves out the division commit and the catalog digest, which later tasks change.

`demo.json.gz` is about 50 KB and is written by the script. The commit dates and identities are pinned, so the same bytes come out on every machine with the same Node version.

### Files

#### 1.1 `test/fixtures/before-source-graphs/content.mjs` (new)

```js
import { readFileSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { runCli } from '../../../src/cli.mjs';

// What a reader of a workspace snapshot can see, apart from the division commit and catalog digest (feature #478, B12).
const byText = (a, b) => (a < b ? -1 : a > b ? 1 : 0);
const sorted = (values) => values.map((value) => JSON.stringify(value)).sort(byText).map((text) => JSON.parse(text));

export function snapshotContent(bundle) {
  const read = (role) => bundle.blobs.get(bundle.manifest.files.find((file) => file.role === role).sha256).toString('utf8');
  const division = (text) => text.replaceAll(bundle.manifest.divisionCommit, '<division>').replaceAll(bundle.manifest.catalogSha256, '<catalog>');
  const projection = JSON.parse(division(read('projection')));
  const impactInput = JSON.parse(division(read('impactInput')));
  for (const source of impactInput.sources) {
    for (const table of ['nodes', 'assertions', 'evidence', 'coverage']) source.graph[table] = sorted(source.graph[table]);
  }
  const files = new Map(bundle.manifest.files.filter((file) => file.role === 'graphEvidence')
    .map((file) => [JSON.stringify([file.sourceId, file.path]), bundle.blobs.get(file.sha256).toString('utf8').split('\n')]));
  const citations = [
    ...impactInput.sources.flatMap((source) => source.graph.evidence.map((evidence) => ({ sourceId: source.id, ...evidence }))),
    ...(impactInput.registry?.bindings ?? []).map((binding) => binding.identityEvidence),
  ];
  const citedText = sorted(citations.map(({ sourceId, path, startLine, endLine }) =>
    [sourceId, path, startLine, endLine, files.get(JSON.stringify([sourceId, path])).slice(startLine - 1, endLine).join('\n')]));
  return { sources: bundle.manifest.sources, projection, impactInput, citedText };
}

/** dist/usage.json's sources when every source consents. Leaves the division's working tree changed. */
export async function publishedUsage({ divisionRoot, checkouts }) {
  const manifest = join(divisionRoot, 'sources.json');
  const { sources } = JSON.parse(readFileSync(manifest, 'utf8'));
  writeFileSync(manifest, JSON.stringify({ sources: sources.map((source) => ({ ...source, publishUsage: true })) }));
  await runCli(['build', ...[...checkouts].flatMap(([id, path]) => ['--checkout', `${id}=${path}`])], { root: divisionRoot });
  return JSON.parse(readFileSync(join(divisionRoot, 'dist/usage.json'), 'utf8')).sources;
}
```

#### 1.2 `test/fixtures/before-source-graphs/record.mjs` (new)

```js
// Records what the demo division published before source graphs were collected (feature #478, B12 and Q3).
// Run once, on the release before the feature, when snapshots were still built from source checkouts:
//   node test/fixtures/before-source-graphs/record.mjs
import { createHash } from 'node:crypto';
import { mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { gzipSync } from 'node:zlib';
import { pinGitEnvironment } from '../deterministic-git.mjs';
import { setup } from '../representative/setup.mjs';
import { buildBundle } from '../../../src/workspace/bundle.mjs';
import { publishedUsage, snapshotContent } from './content.mjs';

pinGitEnvironment();
const directory = mkdtempSync(join(tmpdir(), 'before-source-graphs-'));
try {
  const { divisionRoot, commit, checkouts } = await setup(join(directory, 'demo'), { profile: 'demo' });
  const snapshot = snapshotContent(buildBundle({ divisionRoot, catalogCommit: commit, registryCommit: commit, checkouts }));
  const combinedSha256 = createHash('sha256').update(readFileSync(join(divisionRoot, 'dist/combined.nq'))).digest('hex');
  const usage = await publishedUsage({ divisionRoot, checkouts });
  writeFileSync(fileURLToPath(new URL('demo.json.gz', import.meta.url)), gzipSync(JSON.stringify({ snapshot, combinedSha256, usage }), { level: 9 }));
} finally { rmSync(directory, { recursive: true, force: true }); }
```

### Steps

- [ ] **Step 1:** Write the two files above.
- [ ] **Step 2:** Run `node test/fixtures/before-source-graphs/record.mjs` twice, with `shasum -a 256 test/fixtures/before-source-graphs/demo.json.gz` after each. Expected: the same digest both times.
- [ ] **Step 3:** Review the staged diff, then commit `test: record what a snapshot held before source graphs were collected` and push. Never run the script again.

---

## Task 2: Interpret a graph apart from reading its checkout

`loadSourceGraph` does three things today: it finds and parses the graph files, checks citations against whole files, and builds the in-memory graph. The third part moves to `interpretSourceGraph`, which asks `fileAt(path)` for a file's blob id and line count. When a graph is collected, `fileAt` is `pinnedReader`, which reads the file. From Task 10, a snapshot answers from what was collected.

Behaviour is unchanged, including `allowUncoveredEvidence`, with one exception: conflicting coverage now makes a graph invalid while it is loaded. Before, the usage projector met it later, outside its guard, and the build failed.

### Files

#### 2.1 `test/collected-graph-loader.test.mjs` (new)

```js
import test from 'node:test';
import assert from 'node:assert/strict';
import { interpretSourceGraph, kitLineCount, loadSourceGraph, pinnedReader } from '../src/c4/graph.mjs';
import { blobId, createGraphSource, usageGraphFiles } from './fixtures/usage/source-graph.mjs';

const configOf = (files) => JSON.parse(files['ontology.config.json']);

test('a graph interpreted from its statements alone equals the one loaded from the checkout', () => {
  const files = usageGraphFiles({ uncoveredEvidence: true });
  const source = createGraphSource(files);
  try {
    const { files: parsed, ...loaded } = loadSourceGraph({ checkout: source.dir, commit: source.commit, config: configOf(files), allowUncoveredEvidence: true });
    assert.deepEqual(parsed.map((file) => file.file), ['graph/graph.ttl']);
    const known = new Map(Object.entries(files).map(([path, text]) => [path, { blobId: blobId(text), lineCount: kitLineCount(text) }]));
    const again = interpretSourceGraph({ quads: parsed.flatMap((file) => file.quads), evidenceSelectors: configOf(files).sourceGraph.evidence, fileAt: (path) => known.get(path), allowUncoveredEvidence: true });
    assert.deepEqual(again, loaded);
  } finally { source.cleanup(); }
});

test('interpretation refuses a citation whose file record does not match', () => {
  const files = usageGraphFiles();
  const source = createGraphSource(files);
  try {
    const { files: parsed } = loadSourceGraph({ checkout: source.dir, commit: source.commit, config: configOf(files) });
    const interpret = (fileAt) => () => interpretSourceGraph({ quads: parsed.flatMap((file) => file.quads), evidenceSelectors: configOf(files).sourceGraph.evidence, fileAt });
    assert.throws(interpret(() => undefined), /evidence path missing/);
    assert.throws(interpret(() => ({ blobId: '0'.repeat(40), lineCount: 99 })), /evidence blob mismatch/);
    assert.throws(interpret((path) => ({ blobId: blobId(files[path]), lineCount: 0 })), /invalid evidence line range/);
  } finally { source.cleanup(); }
});

test('conflicting coverage makes the graph invalid, whether or not uncovered evidence is allowed', () => {
  const files = usageGraphFiles();
  files['graph/graph.ttl'] += ':clash a kit:GraphCoverage ; kit:pathSelector "src/**" ; kit:priority 0 ; kit:status kit:unknown ; kit:reason "clash" .\n';
  const source = createGraphSource(files);
  try {
    for (const allowUncoveredEvidence of [true, false]) {
      assert.throws(() => loadSourceGraph({ checkout: source.dir, commit: source.commit, config: configOf(files), allowUncoveredEvidence }), /conflicting coverage priority/);
    }
  } finally { source.cleanup(); }
});

test('pinnedReader reads each file once and gives its text, blob id and line count', () => {
  const source = createGraphSource({ 'a.txt': 'one\r\ntwo' });
  try {
    const read = pinnedReader(source.dir, source.commit);
    assert.deepEqual(read('a.txt'), { text: 'one\r\ntwo', blobId: blobId('one\r\ntwo'), lineCount: 2 });
    assert.equal(read('a.txt'), read('a.txt'));
    assert.equal(read('absent.txt'), null);
  } finally { source.cleanup(); }
});
```

#### 2.2 `src/c4/graph.mjs`

```diff
--- a/src/c4/graph.mjs
+++ b/src/c4/graph.mjs
@@ -23,14 +23,34 @@
   const c=found[0]; return {status:c.status,reason:c.reason,coverageIri:c.iri};
 }
-export function loadSourceGraph({checkout,commit,config,allowUncoveredEvidence=false}) {
+const unavailable=reason=>({status:'unavailable',reason,nodes:new Map(),assertions:new Map(),evidence:new Map(),coverage:[]});
+/** The Ontology Kit's line count: LF bytes, plus one when a non-empty file does not end in LF (ADR 0060). */
+export const kitLineCount=text=>text.split('\n').length-1+(text.length>0&&!text.endsWith('\n')?1:0);
+const blobOf=text=>{const bytes=Buffer.from(text); return createHash('sha1').update(`blob ${bytes.length}\0`).update(bytes).digest('hex');};
+/** Reads one file at a commit once, with its blob id and line count; null when it is absent. */
+export function pinnedReader(checkout,commit) {
+  const reads=new Map();
+  return path=>{
+    if(!reads.has(path)) {const text=readAtCommit(checkout,commit,path); reads.set(path,text===null?null:{text,blobId:blobOf(text),lineCount:kitLineCount(text)});}
+    return reads.get(path);
+  };
+}
+/** Loads a source's graph from an open checkout and verifies every citation against the whole file. */
+export function loadSourceGraph({checkout,commit,config,allowUncoveredEvidence=false,read=pinnedReader(checkout,commit)}) {
   const cfg=config?.sourceGraph;
-  if(!cfg?.enabled) return {status:'unavailable',reason:'Source graph not enabled',nodes:new Map(),assertions:new Map(),evidence:new Map(),coverage:[]};
+  if(!cfg?.enabled) return unavailable('Source graph not enabled');
   const entries=listAtCommit(checkout,commit,cfg.root);
-  if(!entries.length) return {status:'unavailable',reason:'Source graph absent at pinned commit',nodes:new Map(),assertions:new Map(),evidence:new Map(),coverage:[]};
-  const files=entries.filter(f=>f.endsWith('.ttl') && !f.endsWith('/graph-schema.ttl'));
-  if(!files.length) throw new Error('present source graph has no Turtle data');
-  const store=new Store();
+  if(!entries.length) return unavailable('Source graph absent at pinned commit');
+  const names=entries.filter(f=>f.endsWith('.ttl') && !f.endsWith('/graph-schema.ttl'));
+  if(!names.length) throw new Error('present source graph has no Turtle data');
   // Read outside the parse guard, so a git failure is never reported as invalid Turtle (feature #441, ADR 0062).
-  for(const file of files) {const text=readAtCommit(checkout,commit,file); try {store.addQuads(new Parser().parse(text));} catch(e) {throw new Error(`invalid Turtle in ${file}: ${e.message}`);} }
+  const files=names.map(file=>{const text=readAtCommit(checkout,commit,file); try {return {file,quads:new Parser().parse(text)};} catch(e) {throw new Error(`invalid Turtle in ${file}: ${e.message}`);} });
+  return {...interpretSourceGraph({quads:files.flatMap(f=>f.quads),evidenceSelectors:cfg.evidence,fileAt:read,allowUncoveredEvidence}),files};
+}
+/**
+ * Validates graph statements and returns the in-memory graph (ADR 0067). fileAt gives a cited file's blobId and
+ * lineCount: from the whole file when the graph is collected, and from dist/graphs.nq when a snapshot is built.
+ */
+export function interpretSourceGraph({quads,evidenceSelectors,fileAt,allowUncoveredEvidence=false}) {
+  const store=new Store(quads);
   const objects=(subject,predicate)=>store.getObjects(n(subject),n(predicate),null);
   const one=(subject,predicate,type,optional=false)=>{const values=objects(subject,predicate); if(optional && !values.length) return undefined; if(values.length!==1 || values[0].termType!==type) throw new Error(`invalid ${predicate} on ${subject}`); return values[0].value;};
@@ -62,7 +82,4 @@
   const lineCounts=new Map();
   const graph={status:'available',schemaVersion,nodes,assertions,evidence,coverage,lineCounts};
-  // Many evidence records cite the same file; read each path once per load of this pinned commit.
-  const reads=new Map();
-  const readOnce=path=>{if(!reads.has(path)) reads.set(path,readAtCommit(checkout,commit,path)); return reads.get(path);};
   for(const iri of resources('GraphEvidence')) {
     const path=one(iri,K+'path','Literal'), startLine=Number(one(iri,K+'startLine','Literal')), endLine=Number(one(iri,K+'endLine','Literal')), blobId=one(iri,K+'blobId','Literal'), roleIri=one(iri,K+'role','NamedNode');
@@ -70,16 +87,13 @@
       roleIri === K + 'role-' + key || (schemaVersion === 1 && roleIri === K + key));
     if (!role) throw new Error(`evidence role selector mismatch on ${iri}: ${roleIri}`);
-    const content=readOnce(path);
-    if(content===null) throw new Error('evidence path missing');
-    const bytes=Buffer.from(content), actual=createHash('sha1').update(`blob ${bytes.length}\0`).update(bytes).digest('hex');
-    if(actual!==blobId) throw new Error('evidence blob mismatch');
-    // The Ontology Kit's line count: LF bytes, plus one when a non-empty file does not end in LF (ADR 0060).
-    const lineCount=content.split('\n').length-1+(content.length>0&&!content.endsWith('\n')?1:0);
-    if(!Number.isSafeInteger(startLine)||!Number.isSafeInteger(endLine)||startLine<1||endLine<startLine||endLine>lineCount) throw new Error('invalid evidence line range');
-    if(!Array.isArray(cfg.evidence?.[role]) || !cfg.evidence[role].some(selector=>matches(selector,path))) throw new Error(`evidence role selector mismatch on ${iri}: ${roleIri}`);
-    // The usage projection filters uncovered evidence instead of refusing the graph (ADR 0064); C4 views and impact keep refusing it.
-    if(!allowUncoveredEvidence && coverageFor(graph,path).status!=='covered') throw new Error('evidence path is not covered');
+    const file=fileAt(path);
+    if(!file) throw new Error('evidence path missing');
+    if(file.blobId!==blobId) throw new Error('evidence blob mismatch');
+    if(!Number.isSafeInteger(startLine)||!Number.isSafeInteger(endLine)||startLine<1||endLine<startLine||endLine>file.lineCount) throw new Error('invalid evidence line range');
+    if(!Array.isArray(evidenceSelectors?.[role]) || !evidenceSelectors[role].some(selector=>matches(selector,path))) throw new Error(`evidence role selector mismatch on ${iri}: ${roleIri}`);
+    // Collection keeps and marks uncovered evidence (feature #478); C4 views and impact refuse it (ADR 0064).
+    if(coverageFor(graph,path).status!=='covered' && !allowUncoveredEvidence) throw new Error('evidence path is not covered');
     evidence.set(iri,{iri,path,startLine,endLine,blobId,role});
-    lineCounts.set(path,lineCount);
+    lineCounts.set(path,file.lineCount);
   }
   for (const iri of resources('GraphNode')) {
```

### Steps

- [ ] **Step 1:** Write the test files above. Run `node --test test/collected-graph-loader.test.mjs test/c4-graph.test.mjs test/c4-schema-compatibility.test.mjs test/usage-coverage.test.mjs`. Expected: FAIL, because `interpretSourceGraph` is not exported.
- [ ] **Step 2:** Write the code. Run the same command. Expected: PASS.
- [ ] **Step 3:** Review the staged diff, then commit `refactor: interpret a source graph apart from reading its checkout` and push.

---

## Task 3: The collected graph format (B2, B4, B9)

This module is the only place that knows the named graphs and terms of ADR 0065. Points to keep:

- A blank node's label is `g`, 16 hex digits of the SHA-256 of the source id and file path, `n`, and its order in the file. N3's `Parser` keeps labels when `blankNodePrefix` is `''`, which is what lets carried statements keep their bytes.
- `evidenceSelectors` is stored as JSON text, because the order of its keys reaches the impact engine's input.
- A statement that two of a source's files repeat is written once.
- `GRAPH_REASONS` and `NOT_COLLECTED` live here so that `src/catalog.mjs` and `src/import-status.mjs` can use them without an import cycle.

### Files

#### 3.1 `test/collected-graph-format.test.mjs` (new)

```js
import test from 'node:test';
import assert from 'node:assert/strict';
import { Parser } from 'n3';
import { TERM, citedStatements, collectedStatements, graphNames, labelBlankNodes, parseGraphs, readCited, renderGraphs } from '../src/collected-graph-format.mjs';

const COMMIT = 'a'.repeat(40);
const parse = (text) => new Parser().parse(`@prefix : <https://example.test/#> . ${text}`);
const text = (quads) => quads.map((item) => `${item.subject.id} ${item.predicate.id} ${item.object.id}`).sort();
const cited = {
  evidenceSelectors: { implementation: ['src/**'], 'selected-document': ['docs/**'] },
  relationshipNames: '{\n  "schemaVersion": 1\n}\n',
  files: new Map([['docs/page é.md', { blobId: 'b'.repeat(40), lineCount: 7, pageHeader: '---\r\ntitle: "A \\"page\\""\r\n\r\n---' }], ['src/a.ts', { blobId: 'c'.repeat(40), lineCount: 3, pageHeader: null }]]),
  evidence: new Map([['https://example.test/#e', { citedText: 'one\r\n\ttwo "quoted" \\ \u2028 é 😀', coverageStatus: 'excluded' }]]),
  bindings: [{ path: 'src/a.ts', startLine: 2, endLine: 3, blobId: 'c'.repeat(40), citedText: 'x\ny' }],
};

test('graph names carry the source and the commit', () => {
  assert.deepEqual(graphNames('owner/name', COMMIT), {
    statements: `urn:division-ontology:source-graph:owner%2Fname:${COMMIT}`,
    cited: `urn:division-ontology:cited:owner%2Fname:${COMMIT}`,
  });
});

test('B2: what the division adds survives being written and read, byte for byte', async () => {
  const file = await renderGraphs([{ id: 'owner/name', commit: COMMIT, statements: [], cited: citedStatements('owner/name', cited) }]);
  const read = collectedStatements(parseGraphs(file), 'owner/name', COMMIT);
  assert.deepEqual(readCited(read.cited), cited);
  assert.ok(read.cited.every((item) => item.predicate.value.startsWith(TERM)), 'B4: every added statement uses a division term');
});

test('B9: blank nodes get repeatable labels that differ between files and sources', async () => {
  const quads = () => parse(':a :p [ :q "1" ] . :b :p [ :q "1" ] .');
  const first = labelBlankNodes(quads(), 'owner/one', 'graph/a.ttl');
  assert.deepEqual(text(first), text(labelBlankNodes(quads(), 'owner/one', 'graph/a.ttl')));
  const labels = (items) => new Set(items.flatMap((item) => [item.subject, item.object]).filter((item) => item.termType === 'BlankNode').map((item) => item.value));
  assert.equal(labels(first).size, 2);
  for (const other of [['owner/one', 'graph/b.ttl'], ['owner/two', 'graph/a.ttl']]) {
    assert.deepEqual([...labels(labelBlankNodes(quads(), ...other))].filter((label) => labels(first).has(label)), []);
  }
});

test('B9: order of entries and statements does not change the bytes, and carrying a source keeps them', async () => {
  const one = { id: 'owner/one', commit: COMMIT, statements: labelBlankNodes(parse(':a :p [ :q "1" ], "x" .'), 'owner/one', 'g.ttl'), cited: citedStatements('owner/one', cited) };
  const two = { id: 'owner/two', commit: COMMIT, statements: parse(':a :p "y" .'), cited: [] };
  const file = await renderGraphs([one, two]);
  assert.equal(await renderGraphs([two, { ...one, statements: [...one.statements].reverse(), cited: [...one.cited].reverse() }]), file);
  const graphs = parseGraphs(file);
  const carried = ['owner/one', 'owner/two'].map((id) => ({ id, commit: COMMIT, ...collectedStatements(graphs, id, COMMIT) }));
  assert.equal(await renderGraphs(carried), file);
});

test('an empty division writes an empty file, and an uncollected source reads as null', async () => {
  assert.equal(await renderGraphs([]), '');
  assert.equal(collectedStatements(parseGraphs(''), 'owner/name', COMMIT), null);
});
```

#### 3.2 `src/collected-graph-format.mjs` (new)

```js
// The named graphs and terms of dist/graphs.nq (feature #478, ADR 0065). No other module knows them.
import { createHash } from 'node:crypto';
import { DataFactory, Parser, Store } from 'n3';
import { nquads } from './output.mjs';

const { blankNode, literal, namedNode, quad } = DataFactory;
const XSD_INTEGER = namedNode('http://www.w3.org/2001/XMLSchema#integer');

/** The generated file, under dist/. */
export const GRAPHS_FILE = 'graphs.nq';
/** The namespace of the terms the division adds. */
export const TERM = 'urn:division-ontology:term:';

/** Why a source has no collected graph, by status (ADR 0066). */
export const GRAPH_REASONS = Object.freeze({
  unavailable: Object.freeze(['graph-not-enabled', 'graph-absent', 'graph-not-collected']),
  invalid: Object.freeze(['graph-invalid']),
});

/** The CollectedGraphStatus of a source last published before graphs were collected. */
export const NOT_COLLECTED = Object.freeze({ status: 'unavailable', reason: Object.freeze({ code: 'graph-not-collected', detail: 'last published before graphs were collected' }) });

const term = (name) => namedNode(TERM + name);
const sha256 = (text) => createHash('sha256').update(text).digest('hex');
const integer = (value) => literal(String(value), XSD_INTEGER);

/** The named graphs of one source at one commit. */
export function graphNames(id, commit) {
  const key = `${encodeURIComponent(id)}:${commit}`;
  return { statements: `urn:division-ontology:source-graph:${key}`, cited: `urn:division-ontology:cited:${key}` };
}

/** Gives a graph file's blank nodes labels made from the source, the file and their order in it. */
export function labelBlankNodes(quads, id, file) {
  const prefix = `g${sha256(`${id}\0${file}`).slice(0, 16)}n`;
  const labels = new Map();
  const relabel = (item) => {
    if (item.termType !== 'BlankNode') return item;
    if (!labels.has(item.value)) labels.set(item.value, blankNode(prefix + labels.size));
    return labels.get(item.value);
  };
  return quads.map((item) => quad(relabel(item.subject), item.predicate, relabel(item.object)));
}

/** The statements the division adds for one source. */
export function citedStatements(id, cited) {
  const out = [];
  const add = (subject, name, object) => out.push(quad(subject, term(name), object));
  const source = namedNode(`urn:division-ontology:source:${encodeURIComponent(id)}`);
  if (cited.evidenceSelectors) add(source, 'evidenceSelectors', literal(JSON.stringify(cited.evidenceSelectors)));
  if (cited.relationshipNames !== null) add(source, 'relationshipNames', literal(cited.relationshipNames));
  for (const [path, file] of cited.files) {
    const subject = namedNode(`urn:division-ontology:cited-file:${encodeURIComponent(id)}:${encodeURIComponent(path)}`);
    add(subject, 'path', literal(path));
    add(subject, 'blobId', literal(file.blobId));
    add(subject, 'lineCount', integer(file.lineCount));
    if (file.pageHeader !== null) add(subject, 'pageHeader', literal(file.pageHeader));
  }
  for (const [iri, entry] of cited.evidence) {
    add(namedNode(iri), 'citedText', literal(entry.citedText));
    add(namedNode(iri), 'coverageStatus', literal(entry.coverageStatus));
  }
  for (const entry of cited.bindings) {
    const { path, startLine, endLine, blobId } = entry;
    const subject = namedNode(`urn:division-ontology:binding-evidence:${encodeURIComponent(id)}:${sha256(JSON.stringify([path, startLine, endLine, blobId])).slice(0, 16)}`);
    add(subject, 'path', literal(path));
    add(subject, 'startLine', integer(startLine));
    add(subject, 'endLine', integer(endLine));
    add(subject, 'blobId', literal(blobId));
    add(subject, 'citedText', literal(entry.citedText));
  }
  return out;
}

/** Writes dist/graphs.nq. Each entry is {id, commit, statements, cited}, with quads in the default graph. */
export async function renderGraphs(entries) {
  const all = [];
  for (const { id, commit, statements, cited } of entries) {
    const names = graphNames(id, commit);
    for (const [items, name] of [[statements, names.statements], [cited, names.cited]]) {
      const graph = namedNode(name);
      for (const item of items) all.push(quad(item.subject, item.predicate, item.object, graph));
    }
  }
  // A store drops a statement that two of a source's files repeat.
  return all.length ? nquads(new Store(all).getQuads()) : '';
}

/** Parses dist/graphs.nq into its named graphs, keeping blank node labels. */
export function parseGraphs(text) {
  const graphs = new Map();
  for (const item of new Parser({ format: 'N-Quads', blankNodePrefix: '' }).parse(text)) {
    if (!graphs.has(item.graph.value)) graphs.set(item.graph.value, []);
    graphs.get(item.graph.value).push(quad(item.subject, item.predicate, item.object));
  }
  return graphs;
}

/** One source's collected statements, or null when the file holds neither of its named graphs. */
export function collectedStatements(graphs, id, commit) {
  const names = graphNames(id, commit);
  const statements = graphs.get(names.statements), cited = graphs.get(names.cited);
  return statements || cited ? { statements: statements ?? [], cited: cited ?? [] } : null;
}

/** Reads the division's own statements back into the shape citedStatements takes. */
export function readCited(quads) {
  const subjects = new Map();
  for (const item of quads) {
    if (!subjects.has(item.subject.value)) subjects.set(item.subject.value, {});
    subjects.get(item.subject.value)[item.predicate.value.slice(TERM.length)] = item.object.value;
  }
  const cited = { evidenceSelectors: null, relationshipNames: null, files: new Map(), evidence: new Map(), bindings: [] };
  for (const [subject, values] of subjects) {
    if (subject.startsWith('urn:division-ontology:cited-file:')) {
      cited.files.set(values.path, { blobId: values.blobId, lineCount: Number(values.lineCount), pageHeader: values.pageHeader ?? null });
    } else if (subject.startsWith('urn:division-ontology:binding-evidence:')) {
      cited.bindings.push({ path: values.path, startLine: Number(values.startLine), endLine: Number(values.endLine), blobId: values.blobId, citedText: values.citedText });
    } else if (subject.startsWith('urn:division-ontology:source:')) {
      if (values.evidenceSelectors !== undefined) cited.evidenceSelectors = JSON.parse(values.evidenceSelectors);
      cited.relationshipNames = values.relationshipNames ?? null;
    } else cited.evidence.set(subject, { citedText: values.citedText, coverageStatus: values.coverageStatus });
  }
  return cited;
}
```

#### 3.3 `src/output.mjs`

```diff
--- a/src/output.mjs
+++ b/src/output.mjs
@@ -38,5 +38,6 @@
 }

-function nquads(quads) {
+/** Serialises quads as N-Quads in one fixed order. */
+export function nquads(quads) {
   const writer = new Writer({ format: 'N-Quads' });
   const key = (item) => JSON.stringify([item.graph.termType, item.graph.id, item.subject.termType, item.subject.id, item.predicate.id, item.object.termType, item.object.id]);
```

### Steps

- [ ] **Step 1:** Write the test files above. Run `node --test test/collected-graph-format.test.mjs`. Expected: FAIL, because the module does not exist.
- [ ] **Step 2:** Write the code. Run the same command. Expected: PASS.
- [ ] **Step 3:** Review the staged diff, then commit `feat: define the collected graph format` and push.

---

## Task 4: Collect one source (B1, B2, B3, B5, B18)

`collectSourceGraph` runs inside the open checkout. `content()` separates the two kinds of failure: git and file system errors are rethrown as `InfrastructureError`, and anything else becomes a status.

- Text is cut by splitting on `\n` only, as the workspace does, so a carriage return stays with its line.
- `pageHeader` keeps the delimiters and every line that starts with `title:` or `confluence_url:`, because the workspace takes the first usable value. It is `null` unless the file is Markdown that opens and closes a front matter block.
- Binding lines are collected even when the source has no graph, so a binding that relies on such a source keeps working (review focus 6).
- A granted source's relationship name declaration is kept as text and judged when a snapshot is built, as today.

### Files

#### 4.1 `test/collected-graphs.test.mjs` (new)

```js
import test from 'node:test';
import assert from 'node:assert/strict';
import { mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { Parser } from 'n3';
import { InfrastructureError } from '../src/errors.mjs';
import { readCited } from '../src/collected-graph-format.mjs';
import { collectSourceGraph, pageHeader, readBindingEvidence } from '../src/collected-graphs.mjs';
import { G, KIT, blobId, createGraphSource, kitLineCount, usageGraphFiles } from './fixtures/usage/source-graph.mjs';

const ID = 'example/booking';
function collect(files, options = {}) {
  const source = createGraphSource(files);
  try { return collectSourceGraph({ id: ID, origin: 'registered', checkout: source.dir, commit: source.commit, ...options }); }
  finally { source.cleanup(); }
}
const lines = (text, start, end) => text.split('\n').slice(start - 1, end).join('\n');
const plain = (quads) => quads.map((item) => JSON.stringify([item.subject.id, item.predicate.id, item.object.id])).sort();

test('B1, B5, Q1: the statements are exactly those of the graph files, without the bundled schema', () => {
  const files = { ...usageGraphFiles(), 'graph/graph-schema.ttl': `<${KIT}GraphNode> <http://www.w3.org/2000/01/rdf-schema#label> "schema" .\n` };
  const { state, statements } = collect(files);
  assert.deepEqual(state, { status: 'available', reason: null });
  assert.deepEqual(plain(statements), plain(new Parser().parse(files['graph/graph.ttl'])));
  assert.ok(statements.some((item) => item.predicate.value === `${KIT}basis` && item.object.value === `${KIT}inferred`), 'inferred stays inferred');
});

test('B2, Q1: every evidence record has its lines exactly as in the file, and the file its blob id', () => {
  const files = usageGraphFiles();
  const { graph, cited } = collect(files);
  const read = readCited(cited);
  assert.equal(read.evidence.size, graph.evidence.size);
  for (const { iri, path, startLine, endLine } of graph.evidence.values()) {
    assert.equal(read.evidence.get(iri).citedText, lines(files[path], startLine, endLine), iri);
    assert.deepEqual(read.files.get(path), { blobId: blobId(files[path]), lineCount: kitLineCount(files[path]), pageHeader: null });
  }
  assert.ok(![...read.evidence.values()].some((entry) => entry.citedText.includes('export function start')), 'an uncited line is not collected');
});

test('B3: evidence outside covered areas is kept, with the area status', () => {
  const read = readCited(collect(usageGraphFiles({ uncoveredEvidence: true })).cited);
  assert.deepEqual(read.evidence.get(`${G}e-vendor`), { citedText: 'export const vendored = true;', coverageStatus: 'excluded' });
  assert.equal(read.evidence.get(`${G}e-api`).coverageStatus, 'covered');
  const narrow = usageGraphFiles();
  narrow['graph/graph.ttl'] = narrow['graph/graph.ttl'].replace('kit:pathSelector "**"', 'kit:pathSelector "docs/**"');
  assert.equal(readCited(collect(narrow).cited).evidence.get(`${G}e-api`).coverageStatus, 'unknown', 'in no area at all');
});

test('B18: a graph that is not enabled, absent or invalid becomes a status, and nothing is collected', () => {
  const files = usageGraphFiles();
  const cases = [
    [{ 'README.md': 'x\n' }, 'unavailable', 'graph-not-enabled', ''],
    [{ 'ontology.config.json': files['ontology.config.json'] }, 'unavailable', 'graph-absent', ''],
    [{ ...files, 'ontology.config.json': '{' }, 'invalid', 'graph-invalid', /^ontology\.config\.json: /],
    [{ ...files, 'graph/graph.ttl': 'not turtle' }, 'invalid', 'graph-invalid', /^invalid Turtle in graph\/graph\.ttl/],
    [{ ...files, 'src/symbols.ts': 'changed\n' }, 'invalid', 'graph-invalid', 'evidence blob mismatch'],
  ];
  for (const [input, status, code, detail] of cases) {
    const log = [];
    const { state, graph, statements, cited } = collect(input, { log: (line) => log.push(line) });
    assert.deepEqual([state.status, state.reason.code, graph, statements, cited], [status, code, null, [], []]);
    if (detail instanceof RegExp) assert.match(state.reason.detail, detail); else assert.equal(state.reason.detail, detail);
    assert.equal(log.length, status === 'invalid' ? 1 : 0);
  }
});

test('B18: a git failure is never a status', () => {
  const source = createGraphSource(usageGraphFiles());
  try { assert.throws(() => collectSourceGraph({ id: ID, origin: 'registered', checkout: source.dir, commit: '0'.repeat(40) }), InfrastructureError); }
  finally { source.cleanup(); }
});

test('B12: a binding\'s lines are collected although no claim cites them, and evidence that does not match is left out', () => {
  const files = usageGraphFiles();
  const evidence = { sourceId: ID, path: 'src/symbols.ts', startLine: 2, endLine: 2, blobId: blobId(files['src/symbols.ts']), reason: 'reviewed' };
  const log = [];
  const bindingEvidence = [evidence, { ...evidence, blobId: '0'.repeat(40) }, { ...evidence, endLine: 9 }, { ...evidence, path: 'absent.ts' }, { ...evidence, path: '../x' }, { ...evidence, sourceId: 'other/source' }];
  const read = readCited(collect(files, { bindingEvidence, log: (line) => log.push(line) }).cited);
  const { sourceId, reason, ...record } = evidence;
  assert.deepEqual(read.bindings, [{ ...record, citedText: 'export function charge() {}' }]);
  assert.equal(log.length, 4);
  const withoutGraph = collect({ 'src/symbols.ts': files['src/symbols.ts'] }, { bindingEvidence: [evidence] });
  assert.equal(withoutGraph.state.status, 'unavailable');
  assert.deepEqual([...readCited(withoutGraph.cited).files.keys()], ['src/symbols.ts']);
});

test('B2: an exported page keeps only its title and address lines, in place', () => {
  assert.equal(pageHeader('p.md', '---\ntitle: T\nspace: S\nconfluence_url: https://c.test/1\n---\nbody\n'), '---\ntitle: T\n\nconfluence_url: https://c.test/1\n---');
  assert.equal(pageHeader('p.MD', '---\r\ntitle: T\r\nspace: S\r\n---\r\nbody'), '---\r\ntitle: T\r\n\n---\r');
  assert.equal(pageHeader('p.md', '---\nspace: S\n---\n'), '---\n\n---', 'a page without a title or address is still a page');
  for (const [path, text] of [['p.txt', '---\ntitle: T\n---\n'], ['p.md', '# T\n'], ['p.md', '---\ntitle: T\n'], ['p.md', '']]) assert.equal(pageHeader(path, text), null);
});

test('a granted source\'s relationship name declaration is kept as text, and a registered one is not', () => {
  const files = { ...usageGraphFiles(), '.division-relationships.json': '{ "schemaVersion": 1 }\n' };
  assert.equal(readCited(collect(files, { origin: 'granted' }).cited).relationshipNames, files['.division-relationships.json']);
  assert.equal(readCited(collect(files).cited).relationshipNames, null);
});

test('bindings that cannot be read are logged and stop nothing', () => {
  const root = mkdtempSync(join(tmpdir(), 'bindings-'));
  try {
    assert.deepEqual(readBindingEvidence(root), []);
    mkdirSync(join(root, 'c4'));
    writeFileSync(join(root, 'c4/bindings.json'), '{');
    const log = [];
    assert.deepEqual(readBindingEvidence(root, (line) => log.push(line)), []);
    assert.match(log[0], /^c4\/bindings\.json: no binding lines collected/);
    writeFileSync(join(root, 'c4/bindings.json'), JSON.stringify({ schemaVersion: 1, bindings: [{ identityEvidence: { sourceId: ID } }] }));
    assert.deepEqual(readBindingEvidence(root), [{ sourceId: ID }]);
  } finally { rmSync(root, { recursive: true, force: true }); }
});
```

#### 4.2 `src/collected-graphs.mjs` (new)

```js
// Collects one source's knowledge graph and cited lines from its open checkout (feature #478, ADR 0066).
import { existsSync, readFileSync } from 'node:fs';
import { join } from 'node:path';
import { citedStatements, labelBlankNodes } from './collected-graph-format.mjs';
import { coverageFor, loadSourceGraph, pinnedReader } from './c4/graph.mjs';
import { readAtCommit } from './c4/git.mjs';
import { InfrastructureError } from './errors.mjs';
import { safeDetail } from './import-status.mjs';
import { DECLARATION_PATH } from './relationships.mjs';

const BINDINGS_PATH = 'c4/bindings.json';
const GIT_COMMIT_FAILURE = /^(?:unavailable|invalid) commit\b/;
const isInfrastructure = (error) => error instanceof InfrastructureError
  || (error && typeof error === 'object' && 'status' in error && 'stderr' in error)
  || GIT_COMMIT_FAILURE.test(error?.message ?? '');

// A git or file system failure stops the build; anything else is a problem with the source's content.
function content(read, failed) {
  try { return read(); } catch (error) {
    if (isInfrastructure(error)) throw new InfrastructureError(error.message, { cause: error });
    return failed(error);
  }
}

const linesOf = (text, startLine, endLine) => text.split('\n').slice(startLine - 1, endLine).join('\n');

/** An exported page's front matter with every line but its title and address left empty, or null for any other file. */
export function pageHeader(path, text) {
  if (!/\.(?:md|markdown)$/i.test(path)) return null;
  const lines = text.split('\n');
  const isDelimiter = (line) => line === '---' || line === '---\r';
  if (!isDelimiter(lines[0])) return null;
  const close = lines.findIndex((line, index) => index > 0 && isDelimiter(line));
  if (close < 0) return null;
  return lines.slice(0, close + 1).map((line, index) => (index === 0 || index === close || /^(?:title|confluence_url):/.test(line) ? line : '')).join('\n');
}

/** The identity evidence of every C4 binding in the division's working tree, or none when the file cannot be read. */
export function readBindingEvidence(root, log = () => {}) {
  const path = join(root, BINDINGS_PATH);
  if (!existsSync(path)) return [];
  try { return JSON.parse(readFileSync(path, 'utf8')).bindings.map((binding) => binding.identityEvidence); }
  catch (error) { log(`${BINDINGS_PATH}: no binding lines collected: ${error.message}`); return []; }
}

function bindingLines(id, bindingEvidence, read, log) {
  const found = new Map();
  for (const evidence of bindingEvidence) {
    if (evidence?.sourceId !== id) continue;
    const { path, startLine, endLine, blobId } = evidence;
    const file = content(() => read(path), () => null);
    const whole = Number.isSafeInteger(startLine) && Number.isSafeInteger(endLine) && startLine >= 1 && endLine >= startLine;
    if (!file || !whole || file.blobId !== blobId || endLine > file.lineCount) {
      log(`${BINDINGS_PATH}: ${path} lines ${startLine}-${endLine} do not match this commit; the binding will be reported as stale`);
      continue;
    }
    found.set(JSON.stringify([path, startLine, endLine]), { path, startLine, endLine, blobId, citedText: linesOf(file.text, startLine, endLine) });
  }
  return [...found.values()];
}

/**
 * Collects a source's graph at the commit its ontology is read from.
 * @param {{id: string, origin: 'registered'|'granted', checkout: string, commit: string, bindingEvidence?: object[], log?: (line: string) => void}} input
 * @returns {{state: {status: string, reason: {code: string, detail: string}|null}, graph: object|null, statements: object[], cited: object[]}}
 *   The CollectedGraphStatus, the verified graph for the usage projector, and the statements of the two named graphs.
 * @throws {InfrastructureError} When git or the file system fails.
 */
export function collectSourceGraph({ id, origin, checkout, commit, bindingEvidence = [], log = () => {} }) {
  const read = pinnedReader(checkout, commit);
  const outcome = content(() => {
    const raw = readAtCommit(checkout, commit, 'ontology.config.json');
    let config;
    try { config = raw === null ? {} : JSON.parse(raw); } catch (error) { throw new Error(`ontology.config.json: ${error.message}`); }
    const graph = loadSourceGraph({ checkout, commit, config, read, allowUncoveredEvidence: true });
    if (graph.status === 'available') return { state: { status: 'available', reason: null }, graph, config };
    const code = graph.reason === 'Source graph not enabled' ? 'graph-not-enabled' : 'graph-absent';
    return { state: { status: 'unavailable', reason: { code, detail: '' } } };
  }, (error) => {
    log(`graph-invalid: ${error.message}`);
    return { state: { status: 'invalid', reason: { code: 'graph-invalid', detail: safeDetail(error.message) } } };
  });
  const { state, graph = null, config } = outcome;
  const cited = { evidenceSelectors: null, relationshipNames: null, files: new Map(), evidence: new Map(), bindings: bindingLines(id, bindingEvidence, read, log) };
  if (graph) {
    cited.evidenceSelectors = config.sourceGraph.evidence ?? null;
    // An unreadable declaration is kept as text that is not a declaration, so a snapshot reports it as invalid.
    if (origin === 'granted') cited.relationshipNames = content(() => readAtCommit(checkout, commit, DECLARATION_PATH), () => '');
    for (const { iri, path, startLine, endLine } of graph.evidence.values()) {
      cited.evidence.set(iri, { citedText: linesOf(read(path).text, startLine, endLine), coverageStatus: coverageFor(graph, path).status });
    }
  }
  for (const path of new Set([...(graph?.evidence.values() ?? []), ...cited.bindings].map((entry) => entry.path))) {
    const { text, blobId, lineCount } = read(path);
    cited.files.set(path, { blobId, lineCount, pageHeader: pageHeader(path, text) });
  }
  const statements = graph ? graph.files.flatMap(({ file, quads }) => labelBlankNodes(quads, id, file)) : [];
  return { state, graph, statements, cited: citedStatements(id, cited) };
}
```

### Steps

- [ ] **Step 1:** Write the test files above. Run `node --test test/collected-graphs.test.mjs`. Expected: FAIL, because the module does not exist.
- [ ] **Step 2:** Write the code. Run the same command. Expected: PASS.
- [ ] **Step 3:** Review the staged diff, then commit `feat: collect a source graph and its cited lines from an open checkout` and push.

---

## Task 5: Publish graphs with the catalog (B1, B4, B5, B9, B17, B18, B19, Q3)

The build collects beside each ontology read, passes the collected graph to the usage projector, carries stale sources from the committed `dist/`, and writes `graphs.nq`. `catalog.json` gains `retired` and `graph` on every source. `retired` is always `false` until Task 13, but it is added now so that fixture commits change only once.

Tests that change meaning, and why:

- The usage tests go through `projectUsage`, a helper that collects and then projects, as the build does.
- A source without usage consent now has its graph read, for collection only. `usage-projection#B11` still holds: nothing reaches `dist/usage.json`.
- `test/impact-publication.test.mjs` now requires cited page text in `dist/graphs.nq` and forbids it in every other published file (review focus 3).

### Files

#### 5.1 `test/collected-graphs-build.test.mjs` (new)

```js
import test from 'node:test';
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { gunzipSync } from 'node:zlib';
import { Parser } from 'n3';
import { InfrastructureError } from '../src/errors.mjs';
import { collectedStatements, parseGraphs, readCited } from '../src/collected-graph-format.mjs';
import { pinGitEnvironment } from './fixtures/deterministic-git.mjs';
import { publishedUsage } from './fixtures/before-source-graphs/content.mjs';
import { createFixtureDivision } from './fixtures/onboarding/fixture-division.mjs';
import { setup } from './fixtures/representative/setup.mjs';
import { usageGraphFiles } from './fixtures/usage/source-graph.mjs';

const REGISTERED = 'example/booking', GRANTED = 'example/granted';
const quiet = { log: () => {} };
const broken = { 'graph/graph.ttl': 'not turtle' };
async function withDivision(run) {
  const division = createFixtureDivision();
  try {
    division.addSource(REGISTERED); division.commitSource(REGISTERED, usageGraphFiles()); division.register(REGISTERED);
    division.addSource(GRANTED); division.commitSource(GRANTED, usageGraphFiles()); division.grant(GRANTED);
    await run(division);
  } finally { division.cleanup(); }
}
const source = (division, id) => division.catalog().sources.find((item) => item.id === id);
const collected = (division, id, commit = source(division, id).commit) => collectedStatements(parseGraphs(division.dist('graphs.nq')), id, commit);

test('B1, B4, B19: registered and granted graphs are collected at the catalog commit, each in its own named graphs', () => withDivision(async (division) => {
  await division.run('build', quiet);
  for (const id of [REGISTERED, GRANTED]) {
    assert.deepEqual([source(division, id).graph, source(division, id).retired], [{ status: 'available', reason: null }, false]);
    assert.equal(source(division, id).commit, division.head(id));
    assert.equal(readCited(collected(division, id).cited).evidence.size, 6);
  }
  assert.equal(parseGraphs(division.dist('graphs.nq')).size, 4);
  assert.match(division.dist('catalog.md'), new RegExp(`\\| ${GRANTED} \\| \`[0-9a-f]{40}\` \\| 1 \\| current \\| available \\|`));
}));

test('B5: a denotation creates no link, equivalence or shared term', () => withDivision(async (division) => {
  await division.run('build', quiet);
  assert.deepEqual(division.catalog().links, []);
  const graphs = new Set(new Parser({ format: 'N-Quads' }).parse(division.dist('combined.nq')).map((item) => item.graph.value.split(':').slice(0, 3).join(':')));
  assert.deepEqual([...graphs].sort(), ['urn:division-ontology:core', 'urn:division-ontology:source']);
  assert.ok(collected(division, REGISTERED).statements.some((item) => item.predicate.value.endsWith('#denotes')));
}));

test('B9: a second build changes nothing, and check names a stale or missing graphs.nq', () => withDivision(async (division) => {
  await division.run('build', quiet);
  const first = division.dist('graphs.nq'), path = join(division.root, 'dist/graphs.nq');
  await division.run('build', quiet);
  assert.equal(division.dist('graphs.nq'), first);
  await division.run('check', quiet);
  writeFileSync(path, `${first}\n`);
  await assert.rejects(division.run('check', quiet), /generated outputs are stale: graphs\.nq/);
  rmSync(path);
  await assert.rejects(division.run('check', quiet), /graphs\.nq/);
}));

test('B18, B19: a broken graph is shown as invalid and blocks nothing, and comes back when fixed', () => withDivision(async (division) => {
  await division.run('build', quiet);
  for (const id of [REGISTERED, GRANTED]) {
    division.commitSource(id, broken);
    await division.run('build', quiet);
    assert.equal(source(division, id).commit, division.head(id), 'the ontology is imported at the new commit');
    assert.deepEqual([source(division, id).graph.status, source(division, id).graph.reason.code], ['invalid', 'graph-invalid']);
    assert.equal(collected(division, id), null, 'no earlier graph stands in');
    assert.match(division.dist('catalog.md'), new RegExp(`${id} .*\\| current \\| invalid: graph-invalid: invalid Turtle in graph/graph\\.ttl`));
    division.commitSource(id, usageGraphFiles());
    await division.run('build', quiet);
    assert.equal(source(division, id).graph.status, 'available');
  }
}));

test('B18: a source with no graph is listed with its reason', () => withDivision(async (division) => {
  division.commitSource(REGISTERED, { 'ontology.config.json': null });
  await division.run('build', quiet);
  assert.deepEqual(source(division, REGISTERED).graph, { status: 'unavailable', reason: { code: 'graph-not-enabled', detail: '' } });
  assert.match(division.dist('catalog.md'), /unavailable: graph-not-enabled \|/);
}));

test('B18: a git failure stops the build and leaves the published files alone', () => withDivision(async (division) => {
  await division.run('build', quiet);
  const before = ['catalog.json', 'graphs.nq'].map((name) => division.dist(name));
  division.commitSource(REGISTERED, { 'src/new.ts': 'x\n' });
  process.env.DIVISION_ONTOLOGY_GIT_MAX_BUFFER_MB = 'none';
  try { await assert.rejects(division.run('build', quiet), InfrastructureError); } finally { delete process.env.DIVISION_ONTOLOGY_GIT_MAX_BUFFER_MB; }
  assert.deepEqual(['catalog.json', 'graphs.nq'].map((name) => division.dist(name)), before);
}));

test('B17: a stale source keeps its graph and cited text, after a failed import and after access is removed', () => withDivision(async (division) => {
  await division.run('build', quiet);
  const { commit } = source(division, GRANTED), before = division.dist('graphs.nq');
  division.commitSource(GRANTED, { 'docs/ontology.ttl': 'not turtle' });
  for (const change of [() => {}, () => division.revoke(GRANTED)]) {
    change();
    await division.run('build', quiet);
    assert.deepEqual([source(division, GRANTED).stale, source(division, GRANTED).commit, source(division, GRANTED).graph.status], [true, commit, 'available']);
    assert.equal(division.dist('graphs.nq'), before);
    await division.run('check', quiet);
  }
  assert.match(division.dist('catalog.md'), new RegExp(`${GRANTED} .*\\| stale \\| available \\|`));
}));

test('B17: a stale source last published before this feature is listed as not collected', () => withDivision(async (division) => {
  await division.run('build', quiet);
  const catalog = division.catalog();
  for (const item of catalog.sources) { delete item.graph; delete item.retired; }
  writeFileSync(join(division.root, 'dist/catalog.json'), JSON.stringify(catalog));
  rmSync(join(division.root, 'dist/graphs.nq'));
  division.revoke(GRANTED);
  await division.run('build', quiet);
  assert.equal(source(division, GRANTED).graph.reason.code, 'graph-not-collected');
  assert.equal(source(division, REGISTERED).graph.status, 'available');
}));

test('B17: a published graph missing from the committed file fails the build', () => withDivision(async (division) => {
  await division.run('build', quiet);
  rmSync(join(division.root, 'dist/graphs.nq'));
  await assert.rejects(division.run('build', quiet), /example\/granted: published source graph is missing from dist\/graphs\.nq/);
}));

test('Q3: combined.nq and the usage records are what the release before this feature published', async () => {
  pinGitEnvironment();
  const before = JSON.parse(gunzipSync(readFileSync(new URL('./fixtures/before-source-graphs/demo.json.gz', import.meta.url))));
  const directory = mkdtempSync(join(tmpdir(), 'collected-q3-'));
  try {
    const { divisionRoot, checkouts } = await setup(join(directory, 'demo'), { profile: 'demo' });
    assert.equal(createHash('sha256').update(readFileSync(join(divisionRoot, 'dist/combined.nq'))).digest('hex'), before.combinedSha256);
    assert.deepEqual(await publishedUsage({ divisionRoot, checkouts }), before.usage);
  } finally { rmSync(directory, { recursive: true, force: true }); }
});
```

#### 5.2 `test/acceptance/usage-projection.test.mjs`

```diff
--- a/test/acceptance/usage-projection.test.mjs
+++ b/test/acceptance/usage-projection.test.mjs
@@ -165,9 +165,9 @@
   }));

-test('B11: usage is off by default and an unconsented graph is never read', async () => withSteward(
+test('B11: usage is off by default, and an unconsented graph is read only to collect it', async () => withSteward(
   { registered: [[REG, {}, notTurtle]], granted: [[GRANTED, notTurtle]] }, ({ entry, lines }) => {
     assert.deepEqual(pick(entry(REG)), { status: 'not-published', reason: 'consent-absent', stale: false });
     assert.deepEqual(pick(entry(GRANTED)), { status: 'not-published', reason: 'consent-absent', stale: false });
-    assert.deepEqual(lines, [], 'neither invalid graph was loaded');
+    assert.ok(lines.every((line) => /: graph-invalid: /.test(line)), 'only collection reports the graphs (publish-full-source-graphs#B18)');
   }));

```

#### 5.3 `test/fixtures/usage/project.mjs` (new)

```js
import { collectSourceGraph } from '../../../src/collected-graphs.mjs';
import { projectSourceUsage } from '../../../src/usage.mjs';

/** Collects a source's graph from its checkout, then projects its usage, as the build does. */
export function projectUsage({ checkout, commit, log, ...options }) {
  return projectSourceUsage({ collected: collectSourceGraph({ id: 'example/booking', origin: 'registered', checkout, commit, log }), log, ...options });
}
```

#### 5.4 `test/impact-publication.test.mjs`

```diff
--- a/test/impact-publication.test.mjs
+++ b/test/impact-publication.test.mjs
@@ -23,5 +23,5 @@
 });

-test('the published catalog never carries cited page text (B29)', async () => {
+test('cited page text is published only in dist/graphs.nq (B29, amended by publish-full-source-graphs#B2)', async () => {
   pinGitEnvironment();
   await withConfluenceFixture(async f => {
@@ -50,5 +50,6 @@
     for (const path of published) {
       const text = readFileSync(path, 'utf8');
-      for (const line of PAGE_TEXT) assert.ok(!text.includes(line), `${path} contains cited page text: ${line}`);
+      const collected = path.endsWith('graphs.nq');
+      for (const line of PAGE_TEXT) assert.equal(text.includes(line), collected, `${path}: ${line}`);
     }
   });
```

#### 5.5 `test/usage-coverage.test.mjs`

```diff
--- a/test/usage-coverage.test.mjs
+++ b/test/usage-coverage.test.mjs
@@ -2,5 +2,5 @@
 import assert from 'node:assert/strict';
 import { loadSourceGraph } from '../src/c4/graph.mjs';
-import { projectSourceUsage } from '../src/usage.mjs';
+import { projectUsage } from './fixtures/usage/project.mjs';
 import { G, createGraphSource, usageGraphFiles } from './fixtures/usage/source-graph.mjs';

@@ -33,5 +33,5 @@
 test('B7, B16: the projection filters evidence outside covered areas instead of refusing the graph', () => {
   const lines = [];
-  const usage = withSource(files(), (source) => projectSourceUsage({ checkout: source.dir, commit: source.commit, consent: { ok: true }, log: (line) => lines.push(line) }));
+  const usage = withSource(files(), (source) => projectUsage({ checkout: source.dir, commit: source.commit, consent: { ok: true }, log: (line) => lines.push(line) }));
   assert.equal(usage.status, 'available');
   assert.equal(usage.reason, null);
@@ -46,5 +46,5 @@
 test('B7: a fully covered graph writes no coverage line', () => {
   const lines = [];
-  withSource(usageGraphFiles(), (source) => projectSourceUsage({ checkout: source.dir, commit: source.commit, consent: { ok: true }, log: (line) => lines.push(line) }));
+  withSource(usageGraphFiles(), (source) => projectUsage({ checkout: source.dir, commit: source.commit, consent: { ok: true }, log: (line) => lines.push(line) }));
   assert.deepEqual(lines, []);
 });
```

#### 5.6 `test/usage-git-buffer.test.mjs`

```diff
--- a/test/usage-git-buffer.test.mjs
+++ b/test/usage-git-buffer.test.mjs
@@ -3,5 +3,5 @@
 import { GIT_MAX_BUFFER_ENV, gitMaxBuffer } from '../src/c4/git.mjs';
 import { InfrastructureError } from '../src/errors.mjs';
-import { projectSourceUsage } from '../src/usage.mjs';
+import { projectUsage } from './fixtures/usage/project.mjs';
 import { createGraphSource, usageGraphFiles } from './fixtures/usage/source-graph.mjs';

@@ -24,8 +24,8 @@
   try {
     process.env[GIT_MAX_BUFFER_ENV] = '1';
-    assert.throws(() => projectSourceUsage({ checkout: source.dir, commit: source.commit, consent: { ok: true } }),
+    assert.throws(() => projectUsage({ checkout: source.dir, commit: source.commit, consent: { ok: true } }),
       (error) => error instanceof InfrastructureError && error.message.includes(`set ${GIT_MAX_BUFFER_ENV}`));
     process.env[GIT_MAX_BUFFER_ENV] = '8';
-    assert.equal(projectSourceUsage({ checkout: source.dir, commit: source.commit, consent: { ok: true } }).status, 'available');
+    assert.equal(projectUsage({ checkout: source.dir, commit: source.commit, consent: { ok: true } }).status, 'available');
   } finally {
     if (before === undefined) delete process.env[GIT_MAX_BUFFER_ENV]; else process.env[GIT_MAX_BUFFER_ENV] = before;
```

#### 5.7 `test/usage-governance.test.mjs`

```diff
--- a/test/usage-governance.test.mjs
+++ b/test/usage-governance.test.mjs
@@ -16,5 +16,5 @@

 test('dist/usage.json is one of the generated files', () => {
-  assert.deepEqual(GENERATED_FILES, ['catalog.json', 'catalog.md', 'combined.nq', 'usage.json']);
+  assert.deepEqual(GENERATED_FILES, ['catalog.json', 'catalog.md', 'combined.nq', 'graphs.nq', 'usage.json']);
   assert.ok(GENERATED_PATHS.includes('dist/usage.json'));
 });
@@ -62,5 +62,5 @@
     git(root, 'add', '--', 'core', 'links', 'division.json', 'sources.json', 'dist/catalog.json', 'dist/catalog.md', 'dist/combined.nq');
     git(root, '-c', 'user.name=Test', '-c', 'user.email=test@example.invalid', 'commit', '-q', '-m', 'before the feature');
-    assert.deepEqual(changedDistPaths(root), ['dist/usage.json']);
+    assert.deepEqual(changedDistPaths(root), ['dist/graphs.nq', 'dist/usage.json']);
     const bodyPath = join(root, '..', `${root.split('/').pop()}-body.md`);
     assert.equal(prepareRefreshBody(root, bodyPath), 'automatic');
```

#### 5.8 `test/usage-kinds.test.mjs`

```diff
--- a/test/usage-kinds.test.mjs
+++ b/test/usage-kinds.test.mjs
@@ -6,5 +6,6 @@
 import { evaluateMergePolicy } from '../src/merge-policy.mjs';
 import { USAGE_KINDS } from '../src/usage-format.mjs';
-import { KIT_KINDS, kindsOutsideKit, projectSourceUsage } from '../src/usage.mjs';
+import { KIT_KINDS, kindsOutsideKit } from '../src/usage.mjs';
+import { projectUsage } from './fixtures/usage/project.mjs';
 import { createFixtureDivision } from './fixtures/onboarding/fixture-division.mjs';
 import { G, KIT, createGraphSource, usageGraphFiles } from './fixtures/usage/source-graph.mjs';
@@ -32,5 +33,5 @@
 function project(usageKinds) {
   const source = createGraphSource(usageGraphFiles());
-  try { return projectSourceUsage({ checkout: source.dir, commit: source.commit, consent: { ok: true }, usageKinds }); } finally { source.cleanup(); }
+  try { return projectUsage({ checkout: source.dir, commit: source.commit, consent: { ok: true }, usageKinds }); } finally { source.cleanup(); }
 }

```

#### 5.9 `test/usage-performance.test.mjs`

```diff
--- a/test/usage-performance.test.mjs
+++ b/test/usage-performance.test.mjs
@@ -2,5 +2,5 @@
 import assert from 'node:assert/strict';
 import { readFileSync } from 'node:fs';
-import { projectSourceUsage } from '../src/usage.mjs';
+import { projectUsage } from './fixtures/usage/project.mjs';
 import { renderUsage } from '../src/usage-format.mjs';
 import { createGraphSource, largeUsageGraphFiles } from './fixtures/usage/source-graph.mjs';
@@ -10,5 +10,5 @@
   try {
     const started = process.hrtime.bigint();
-    const usage = projectSourceUsage({ checkout: source.dir, commit: source.commit, consent: { ok: true } });
+    const usage = projectUsage({ checkout: source.dir, commit: source.commit, consent: { ok: true } });
     const text = renderUsage({ namespace: 'https://example.test/division#', catalogJson: '{}\n',
       sources: [{ id: 'example/large', origin: 'registered', url: source.dir, commit: source.commit, stale: false, usage }] });
```

#### 5.10 `test/usage-projector.test.mjs`

```diff
--- a/test/usage-projector.test.mjs
+++ b/test/usage-projector.test.mjs
@@ -3,4 +3,5 @@
 import { execFileSync } from 'node:child_process';
 import { projectSourceUsage, registeredConsent } from '../src/usage.mjs';
+import { projectUsage } from './fixtures/usage/project.mjs';
 import { assembleProjection, validateProjection } from '../src/usage-format.mjs';
 import { G, KIT, SECRET_CONTENT, SECRET_DEFINITION, blobId, createGraphSource, kitLineCount, usageGraphFiles } from './fixtures/usage/source-graph.mjs';
@@ -11,5 +12,5 @@
 test.before(() => {
   source = createGraphSource(files);
-  usage = projectSourceUsage({ checkout: source.dir, commit: source.commit, consent: { ok: true } });
+  usage = projectUsage({ checkout: source.dir, commit: source.commit, consent: { ok: true } });
 });
 test.after(() => source.cleanup());
@@ -33,5 +34,5 @@
 test('B25: consent warnings go to the build log before the graph is considered', () => {
   const lines = [];
-  const result = projectSourceUsage({ checkout: '/nonexistent', commit: 'not-a-commit', consent: registeredConsent({ publishUsage: 'yes' }), log: (line) => lines.push(line) });
+  const result = projectSourceUsage({ collected: null, consent: registeredConsent({ publishUsage: 'yes' }), log: (line) => lines.push(line) });
   assert.equal(result.reason, 'consent-invalid');
   assert.deepEqual(lines, ['consent-invalid: publishUsage in sources.json must be true or false, not a string']);
@@ -39,5 +40,5 @@

 test('B11: without consent the graph is not read', () => {
-  const result = projectSourceUsage({ checkout: '/nonexistent', commit: 'not-a-commit', consent: { ok: false, reason: 'consent-invalid' } });
+  const result = projectSourceUsage({ collected: null, consent: { ok: false, reason: 'consent-invalid' } });
   assert.deepEqual(result, { status: 'not-published', reason: 'consent-invalid', leftOut: null, nodes: [], records: [] });
 });
```

#### 5.11 `test/usage-registered.test.mjs`

```diff
--- a/test/usage-registered.test.mjs
+++ b/test/usage-registered.test.mjs
@@ -19,9 +19,9 @@
 }

-test('B11: a registered source without publishUsage is not published and its graph is not read', async () => {
+test('B11: a registered source without publishUsage is not published, whatever its graph holds', async () => {
   const { division, entry, lines } = await build({ extra: {}, files: { ...usageGraphFiles(), 'graph/graph.ttl': '@prefix : <x> . this is not turtle' } });
   try {
     assert.deepEqual({ status: entry.status, reason: entry.reason, records: entry.records }, { status: 'not-published', reason: 'consent-absent', records: [] });
-    assert.deepEqual(lines, [], 'the invalid graph was never loaded');
+    assert.ok(lines.every((line) => line.startsWith(`${ID}: graph-invalid: `)), 'the graph is read for collection only');
   } finally { division.cleanup(); }
 });
```

#### 5.12 `test/usage-status.test.mjs`

```diff
--- a/test/usage-status.test.mjs
+++ b/test/usage-status.test.mjs
@@ -1,5 +1,5 @@
 import test from 'node:test';
 import assert from 'node:assert/strict';
-import { projectSourceUsage } from '../src/usage.mjs';
+import { projectUsage } from './fixtures/usage/project.mjs';
 import { InfrastructureError } from '../src/errors.mjs';
 import { createGraphSource, usageGraphFiles } from './fixtures/usage/source-graph.mjs';
@@ -11,5 +11,5 @@
   const lines = [];
   try {
-    return { usage: projectSourceUsage({ checkout: source.dir, commit: source.commit, consent, log: (line) => lines.push(line) }), lines };
+    return { usage: projectUsage({ checkout: source.dir, commit: source.commit, consent, log: (line) => lines.push(line) }), lines };
   } finally { source.cleanup(); }
 }
@@ -51,5 +51,5 @@
   const source = createGraphSource(usageGraphFiles());
   try {
-    assert.throws(() => projectSourceUsage({ checkout: source.dir, commit: '0'.repeat(40), consent }),
+    assert.throws(() => projectUsage({ checkout: source.dir, commit: '0'.repeat(40), consent }),
       (error) => error instanceof InfrastructureError && /unavailable commit/.test(error.message));
   } finally { source.cleanup(); }
```

#### 5.13 `src/catalog.mjs`

```diff
--- a/src/catalog.mjs
+++ b/src/catalog.mjs
@@ -1,4 +1,5 @@
 import { readFileSync } from 'node:fs';
 import { DataFactory } from 'n3';
+import { NOT_COLLECTED } from './collected-graph-format.mjs';

 const RDF_TYPE = 'http://www.w3.org/1999/02/22-rdf-syntax-ns#type';
@@ -91,5 +92,5 @@
     relations.push(...projected.relations);
     rules.push(...rulesFor(source.quads, source.id));
-    sourceSummaries.push({ id: source.id, commit: source.commit, namespace: source.namespace, conceptCount: projected.concepts.length, origin: source.origin ?? 'registered', stale: source.stale ?? false });
+    sourceSummaries.push({ id: source.id, commit: source.commit, namespace: source.namespace, conceptCount: projected.concepts.length, origin: source.origin ?? 'registered', stale: source.stale ?? false, retired: source.retired ?? false, graph: source.graph?.state ?? NOT_COLLECTED });
     const graph = namedNode(`urn:division-ontology:source:${encodeURIComponent(source.id)}:${source.commit}`);
     namedQuads.push(...source.quads.map((item) => quad(item.subject, item.predicate, item.object, graph)));
```

#### 5.14 `src/cli.mjs`

```diff
--- a/src/cli.mjs
+++ b/src/cli.mjs
@@ -5,4 +5,6 @@
 import { pathToFileURL } from 'node:url';
 import { buildCatalog, loadLinks } from './catalog.mjs';
+import { GRAPHS_FILE, renderGraphs } from './collected-graph-format.mjs';
+import { collectSourceGraph, readBindingEvidence } from './collected-graphs.mjs';
 import { parseTurtle, readSourceOntology } from './rdf.mjs';
 import { loadSources, resolveSource } from './sources.mjs';
@@ -82,10 +84,15 @@
   const usageEntries = [];
   for (const kind of kindsOutsideKit(usageKinds)) log(`usage kinds: ${kind} is not an Ontology Kit kind`);
+  const bindingEvidence = readBindingEvidence(root, log);
   for (const source of configuredSources) {
     const resolved = resolveSource(source, overrides);
     try {
-      sources.push({ id: source.id, namespace: source.namespace, commit: resolved.commit, quads: readSourceOntology(source, resolved.directory, resolved.commit) });
-      const usage = projectSourceUsage({ checkout: resolved.directory, commit: resolved.commit, consent: registeredConsent(source), log: (line) => log(`${source.id}: ${line}`), usageKinds });
-      usageEntries.push({ id: source.id, origin: 'registered', url: source.url, commit: resolved.commit, stale: false, usage });
+      const { commit, directory: checkout } = resolved;
+      const sourceLog = (line) => log(`${source.id}: ${line}`);
+      const quads = readSourceOntology(source, checkout, commit);
+      const graph = collectSourceGraph({ id: source.id, origin: 'registered', checkout, commit, bindingEvidence, log: sourceLog });
+      sources.push({ id: source.id, namespace: source.namespace, commit, quads, graph });
+      const usage = projectSourceUsage({ collected: graph, consent: registeredConsent(source), log: sourceLog, usageKinds });
+      usageEntries.push({ id: source.id, origin: 'registered', url: source.url, commit, stale: false, usage });
       if (source.linksPath) {
         const sourceLinks = loadLinks(join(root, source.linksPath));
@@ -96,5 +103,5 @@
   }
   const reservedNamespaces = new Map([[namespace, 'division core'], ...configuredSources.map((source) => [source.namespace, source.id])]);
-  const outcomes = importGrantedSources({ repositories: discovery.repositories, published, urlFor: options.urlFor, checkoutOverrides: overrides, log, divisionNamespace: namespace, usageKinds });
+  const outcomes = importGrantedSources({ repositories: discovery.repositories, published, urlFor: options.urlFor, checkoutOverrides: overrides, log, divisionNamespace: namespace, usageKinds, bindingEvidence });
   const granted = classifyGrantedSources({ discovery, outcomes, published, registeredIds, reservedNamespaces });
   const { catalog, quads } = buildCatalog({ coreQuads, sources: [...sources, ...granted.sources], links, coreNamespace: namespace, importStatus: granted.rows });
@@ -105,4 +112,5 @@
   }
   const outputs = await renderOutputs(catalog, quads);
+  outputs[GRAPHS_FILE] = await renderGraphs([...sources, ...granted.sources].map(({ id, commit, graph }) => ({ id, commit, statements: graph.statements, cited: graph.cited })));
   outputs[USAGE_FILE] = renderUsage({ namespace, catalogJson: outputs['catalog.json'], sources: usageEntries });
   if (command === 'check') {
```

#### 5.15 `src/granted-sources.mjs`

```diff
--- a/src/granted-sources.mjs
+++ b/src/granted-sources.mjs
@@ -1,3 +1,4 @@
 import { execFileSync } from 'node:child_process';
+import { collectSourceGraph } from './collected-graphs.mjs';
 import { InfrastructureError } from './errors.mjs';
 import { IMPORT_CONFIG_MAX_BYTES, IMPORT_CONFIG_PATH, parseImportConfiguration } from './import-config.mjs';
@@ -30,5 +31,5 @@
 }

-function importOne(repository, urlFor, checkoutOverrides, log, divisionNamespace, usageKinds) {
+function importOne(repository, urlFor, checkoutOverrides, log, divisionNamespace, usageKinds, bindingEvidence) {
   const { id, defaultBranch } = repository;
   let resolved;
@@ -44,8 +45,9 @@
       const foreign = foreignSubject(quads, namespace);
       if (foreign) return { id, attemptedCommit: commit, result: { ok: false, reason: reason('concept-outside-namespace', foreign) } };
-      // Usage is read while the checkout is open; it never changes the import result (ADRs 0061, 0062).
+      const graph = collectSourceGraph({ id, origin: 'granted', checkout: directory, commit, bindingEvidence, log: (line) => log(`${id}: ${line}`) });
+      // Consent is read while the checkout is open; it never changes the import result (ADRs 0061, 0062).
       const consent = readGrantedConsent({ checkout: directory, commit, git, namespace: divisionNamespace });
-      const usage = projectSourceUsage({ checkout: directory, commit, consent, log: (line) => log(`${id}: ${line}`), usageKinds });
-      return { id, attemptedCommit: commit, result: { ok: true, namespace, quads }, usage };
+      const usage = projectSourceUsage({ collected: graph, consent, log: (line) => log(`${id}: ${line}`), usageKinds });
+      return { id, attemptedCommit: commit, result: { ok: true, namespace, quads }, graph, usage };
     } catch (error) {
       if (!REASON_CODES.includes(error.code)) throw error;
@@ -58,8 +60,8 @@
 }

-export function importGrantedSources({ repositories, published, urlFor = (id) => `https://github.com/${id}.git`, checkoutOverrides = new Map(), log = () => {}, divisionNamespace, usageKinds }) {
+export function importGrantedSources({ repositories, published, urlFor = (id) => `https://github.com/${id}.git`, checkoutOverrides = new Map(), log = () => {}, divisionNamespace, usageKinds, bindingEvidence = [] }) {
   return [...repositories]
     .sort((a, b) => byCodepoint(a.id, b.id))
     .filter((repository) => repository.hasConfig || published.has(repository.id))
-    .map((repository) => importOne(repository, urlFor, checkoutOverrides, log, divisionNamespace, usageKinds));
+    .map((repository) => importOne(repository, urlFor, checkoutOverrides, log, divisionNamespace, usageKinds, bindingEvidence));
 }
```

#### 5.16 `src/import-status.mjs`

```diff
--- a/src/import-status.mjs
+++ b/src/import-status.mjs
@@ -2,4 +2,5 @@
 import { join } from 'node:path';
 import { Parser } from 'n3';
+import { GRAPHS_FILE, NOT_COLLECTED, collectedStatements, parseGraphs } from './collected-graph-format.mjs';

 export const STATUSES = ['current', 'invalid', 'not configured', 'access removed'];
@@ -53,5 +54,5 @@
   const conflict = (holder) => reason('namespace-conflict', `overlaps ${holder}`);
   const carry = (id, previous) => {
-    sources.push({ id, namespace: previous.namespace, commit: previous.commit, quads: previous.quads, origin: 'granted', stale: true });
+    sources.push({ id, namespace: previous.namespace, commit: previous.commit, quads: previous.quads, graph: previous.graph, origin: 'granted', stale: true });
     if (!reserved.has(previous.namespace)) reserved.set(previous.namespace, id);
   };
@@ -85,5 +86,5 @@
       if (previous && previous.namespace !== namespace && reserved.get(previous.namespace) === id) reserved.delete(previous.namespace);
       rows.push(row(id, 'current', outcome.attemptedCommit, outcome.attemptedCommit));
-      sources.push({ id, namespace, commit: outcome.attemptedCommit, quads, origin: 'granted', stale: false });
+      sources.push({ id, namespace, commit: outcome.attemptedCommit, quads, graph: outcome.graph, origin: 'granted', stale: false });
       reserved.set(namespace, id);
       continue;
@@ -106,9 +107,13 @@
   if (!granted.length) return published;
   const all = new Parser({ format: 'N-Quads', blankNodePrefix: '' }).parse(readFileSync(join(root, 'dist/combined.nq'), 'utf8'));
-  for (const { id, commit, namespace } of granted) {
+  const graphsPath = join(root, 'dist', GRAPHS_FILE);
+  const graphs = parseGraphs(existsSync(graphsPath) ? readFileSync(graphsPath, 'utf8') : '');
+  for (const { id, commit, namespace, graph: state = NOT_COLLECTED } of granted) {
     const graph = `urn:division-ontology:source:${encodeURIComponent(id)}:${commit}`;
     const quads = all.filter((item) => item.graph.value === graph);
     if (!quads.length) throw new Error(`${id}: published graph is missing from dist/combined.nq`);
-    published.set(id, { commit, namespace, quads });
+    const collected = collectedStatements(graphs, id, commit);
+    if (state.status === 'available' && !collected) throw new Error(`${id}: published source graph is missing from dist/${GRAPHS_FILE}`);
+    published.set(id, { commit, namespace, quads, graph: { state, statements: [], cited: [], ...collected } });
   }
   return published;
```

#### 5.17 `src/output.mjs`

```diff
--- a/src/output.mjs
+++ b/src/output.mjs
@@ -4,5 +4,5 @@

 /** Every file under dist/ that the build generates (ADR 0063). */
-export const GENERATED_FILES = Object.freeze(['catalog.json', 'catalog.md', 'combined.nq', 'usage.json']);
+export const GENERATED_FILES = Object.freeze(['catalog.json', 'catalog.md', 'combined.nq', 'graphs.nq', 'usage.json']);
 /** The same files as repository paths. */
 export const GENERATED_PATHS = Object.freeze(GENERATED_FILES.map((name) => `dist/${name}`));
@@ -10,7 +10,9 @@
 const cell = (value) => String(value ?? '').replace(/\|/g, '\\|').replace(/\r?\n/g, ' ').trim();

+const graphState = ({ status, reason }) => cell(reason ? `${status}: ${[reason.code, reason.detail].filter(Boolean).join(': ')}` : status);
+
 function markdown(catalog) {
-  const lines = ['# Division ontology catalog', '', `Shared core version: ${catalog.core.version ?? 'unversioned'}. Concepts: ${catalog.core.conceptCount}.`, '', '## Sources', '', '| Repository | Commit | Concepts |', '| --- | --- | ---: |'];
-  for (const source of catalog.sources) lines.push(`| ${source.id} | \`${source.commit}\` | ${source.conceptCount} |`);
+  const lines = ['# Division ontology catalog', '', `Shared core version: ${catalog.core.version ?? 'unversioned'}. Concepts: ${catalog.core.conceptCount}.`, '', '## Sources', '', '| Repository | Commit | Concepts | State | Graph |', '| --- | --- | ---: | --- | --- |'];
+  for (const source of catalog.sources) lines.push(`| ${source.id} | \`${source.commit}\` | ${source.conceptCount} | ${source.retired ? 'retired' : source.stale ? 'stale' : 'current'} | ${graphState(source.graph)} |`);
   if (catalog.importStatus?.length) {
     lines.push('', '## Import status', '', '| Repository | Status | Attempted commit | Published commit | Reason |', '| --- | --- | --- | --- | --- |');
```

#### 5.18 `src/usage.mjs`

```diff
--- a/src/usage.mjs
+++ b/src/usage.mjs
@@ -2,7 +2,5 @@
 import { existsSync, readFileSync } from 'node:fs';
 import { join } from 'node:path';
-import { coverageFor, loadSourceGraph } from './c4/graph.mjs';
-import { readAtCommit } from './c4/git.mjs';
-import { InfrastructureError } from './errors.mjs';
+import { coverageFor } from './c4/graph.mjs';
 import { KIT, USAGE_FILE, USAGE_KINDS, USAGE_SCHEMA_VERSION, notPublished } from './usage-format.mjs';

@@ -13,5 +11,4 @@

 const DECISION = KIT + 'decision';
-const GIT_COMMIT_FAILURE = /^(?:unavailable|invalid) commit\b/;

 /** Every graph kind the Ontology Kit schema defines; a division may list others (ADR 0064). */
@@ -101,36 +98,6 @@
 }

-const isInfrastructure = (error) => error instanceof InfrastructureError
-  || (error && typeof error === 'object' && 'status' in error && 'stderr' in error)
-  || GIT_COMMIT_FAILURE.test(error?.message ?? '');
-
 const unavailable = (reason) => ({ status: 'unavailable', reason, leftOut: null, nodes: [], records: [] });

-function invalid(log, message) {
-  log(`graph-invalid: ${message}`);
-  return { status: 'invalid', reason: 'graph-invalid', leftOut: null, nodes: [], records: [] };
-}
-
-function readGraph(checkout, commit, log) {
-  let config;
-  try {
-    const raw = readAtCommit(checkout, commit, 'ontology.config.json');
-    config = raw === null ? {} : JSON.parse(raw);
-  } catch (error) {
-    if (isInfrastructure(error)) throw new InfrastructureError(error.message, { cause: error });
-    return { failure: invalid(log, `ontology.config.json: ${error.message}`) };
-  }
-  try {
-    const graph = loadSourceGraph({ checkout, commit, config, allowUncoveredEvidence: true });
-    if (graph.status === 'unavailable') {
-      return { failure: unavailable(graph.reason === 'Source graph not enabled' ? 'graph-not-enabled' : 'graph-absent') };
-    }
-    return { graph };
-  } catch (error) {
-    if (isInfrastructure(error)) throw new InfrastructureError(error.message, { cause: error });
-    return { failure: invalid(log, error.message) };
-  }
-}
-
 function coveredEvidence(graph, evidenceIris) {
   return evidenceIris
@@ -141,17 +108,16 @@

 /**
- * Projects one source's usage from its source graph, inside the open checkout (ADR 0062).
- * @param {{checkout: string, commit: string, consent: {ok: boolean, reason?: string, warnings?: string[]}, log?: (line: string) => void,
- *   usageKinds?: string[]}} input The verified checkout, the commit the catalog reads, the source's consent, a build log
+ * Projects one source's usage from its collected graph (ADRs 0062, 0066).
+ * @param {{collected: {state: object, graph: object|null}, consent: {ok: boolean, reason?: string, warnings?: string[]}, log?: (line: string) => void,
+ *   usageKinds?: string[]}} input What collectSourceGraph returned, the source's consent, a build log
  *   writer, and the division's usage kinds (the five defaults unless division.json lists others, B27). The consent's
  *   warnings go to the build log first (B25).
  * @returns {{status: string, reason: string|null, leftOut: object|null, nodes: object[], records: object[]}} The Usage.
- * @throws {InfrastructureError} When git or the file system fails, so the build stops instead of publishing a wrong status.
  */
-export function projectSourceUsage({ checkout, commit, consent, log = () => {}, usageKinds = USAGE_KINDS }) {
+export function projectSourceUsage({ collected, consent, log = () => {}, usageKinds = USAGE_KINDS }) {
   for (const warning of consent.warnings ?? []) log(warning);
   if (!consent.ok) return notPublished(consent.reason);
-  const { graph, failure } = readGraph(checkout, commit, log);
-  if (failure) return failure;
+  const { state, graph } = collected;
+  if (state.status !== 'available') return { ...unavailable(state.reason.code), status: state.status };
   const kinds = new Set(usageKinds);
   const leftOut = { inferred: 0, noUsageKind: 0, noCoveredEvidence: 0 };
```

### Steps

- [ ] **Step 1:** Write the test files above. Run `node --test test/collected-graphs-build.test.mjs test/usage-*.test.mjs test/impact-publication.test.mjs`. Expected: FAIL, because no build writes `graphs.nq`.
- [ ] **Step 2:** Write the code. Run the same command. Expected: PASS.
- [ ] **Step 3:** Review the staged diff, then commit `feat: publish source graphs with the catalog` and push.
- [ ] **Step 4:** Run `node --test test/acceptance/usage-projection.test.mjs test/acceptance/onboarding.test.mjs`. Expected: PASS. If anything fails, fix it with a follow-up commit before Task 6.

---

## Task 6: Verify graphs in catalog refreshes (B10)

`verifyRefresh` rebuilds in a temporary folder. The bindings decide which lines are collected, so `c4/` is copied too. The classifier does not change: it looks at the catalog and `combined.nq`, so a graph change is never a reason for review.

### Files

#### 6.1 `test/collected-graphs-refresh.test.mjs` (new)

```js
import test from 'node:test';
import assert from 'node:assert/strict';
import { appendFileSync, mkdirSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { evaluateMergePolicy } from '../src/merge-policy.mjs';
import { verifyRefresh } from '../src/verify-refresh.mjs';
import { createFixtureDivision } from './fixtures/onboarding/fixture-division.mjs';
import { blobId, usageGraphFiles } from './fixtures/usage/source-graph.mjs';

const ID = 'example/booking';
const quiet = { log: () => {} };

async function withRefresh(run) {
  const division = createFixtureDivision();
  try {
    const files = usageGraphFiles();
    division.addSource(ID); division.commitSource(ID, files); division.register(ID);
    mkdirSync(join(division.root, 'c4'));
    writeFileSync(join(division.root, 'c4/bindings.json'), JSON.stringify({ schemaVersion: 1, bindings: [{ identityEvidence: { sourceId: ID, path: 'src/symbols.ts', startLine: 2, endLine: 2, blobId: blobId(files['src/symbols.ts']), reason: 'reviewed' } }] }));
    await division.run('build', quiet);
    division.commitSource(ID, { 'graph/graph.ttl': files['graph/graph.ttl'].replace('rdfs:label "pg"', 'rdfs:label "PostgreSQL"') });
    const candidate = division.cloneRoot();
    await division.run('build', { root: candidate, ...quiet });
    const changedPaths = ['dist/catalog.json', 'dist/catalog.md', 'dist/graphs.nq', 'dist/usage.json'];
    const verify = () => verifyRefresh({ baseRoot: division.root, candidateDist: join(candidate, 'dist'), changedPaths, checkoutOverrides: division.overrides(), grantProvider: division.provider, urlFor: division.urlFor });
    await run({ division, candidate, changedPaths, verify });
  } finally { division.cleanup(); }
}

test('B10: a graph change, with binding lines, is verified and merges without a steward', () => withRefresh(async ({ division, candidate, changedPaths, verify }) => {
  assert.match(division.dist('graphs.nq', candidate), /"PostgreSQL"/);
  assert.match(division.dist('graphs.nq', candidate), /binding-evidence/);
  const classification = await verify();
  assert.deepEqual(classification, { mode: 'automatic', reasons: [] });
  assert.equal(evaluateMergePolicy({ changedPaths, classification, reviews: [], headSha: 'a'.repeat(40), stewardLogins: ['steward-one'] }).allowed, true);
}));

test('B10: a graphs.nq that differs from a fresh build is refused', () => withRefresh(async ({ candidate, verify }) => {
  appendFileSync(join(candidate, 'dist/graphs.nq'), '<urn:x> <urn:y> "tampered" <urn:z> .\n');
  await assert.rejects(verify(), /dist\/graphs\.nq does not match a fresh build/);
}));
```

#### 6.2 `src/verify-refresh.mjs`

```diff
--- a/src/verify-refresh.mjs
+++ b/src/verify-refresh.mjs
@@ -24,4 +24,6 @@
     cpSync(join(baseRoot, 'core'), join(temporary, 'core'), { recursive: true });
     cpSync(join(baseRoot, 'links'), join(temporary, 'links'), { recursive: true });
+    // C4 bindings are a build input: the build collects the lines they cite (ADR 0066).
+    if (existsSync(join(baseRoot, 'c4'))) cpSync(join(baseRoot, 'c4'), join(temporary, 'c4'), { recursive: true });
     cpSync(join(baseRoot, 'sources.json'), join(temporary, 'sources.json'));
     cpSync(join(baseRoot, 'division.json'), join(temporary, 'division.json'));
```

### Steps

- [ ] **Step 1:** Write the test files above. Run `node --test test/collected-graphs-refresh.test.mjs`. Expected: FAIL, because the fresh build has no binding lines and so does not match.
- [ ] **Step 2:** Write the code. Run the same command. Expected: PASS.
- [ ] **Step 3:** Review the staged diff, then commit `feat: verify collected graphs in catalog refreshes` and push.

---

## Task 7: Document the file and what registering publishes

From Task 5, registering a source publishes its graph and the lines it cites, so the consent wording ships in this increment. The guide grows in later tasks: publishing a workspace in Task 11, retirement in Task 13 and the queries in Task 15.

### Files

#### 7.1 `test/source-graph-docs.test.mjs` (new)

```js
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { GRAPH_REASONS, TERM, citedStatements } from '../src/collected-graph-format.mjs';

const read = (path) => readFileSync(new URL(`../${path}`, import.meta.url), 'utf8');

test('B8: the guide names every named graph, division term, status and reason', () => {
  const guide = read('docs/source-graphs.md');
  const cited = { evidenceSelectors: {}, relationshipNames: '', files: new Map([['a.md', { blobId: '', lineCount: 1, pageHeader: '' }]]), evidence: new Map([['urn:e', { citedText: '', coverageStatus: '' }]]), bindings: [{ path: 'a.md', startLine: 1, endLine: 1, blobId: '', citedText: '' }] };
  const terms = new Set(citedStatements('owner/name', cited).map((item) => item.predicate.value.slice(TERM.length)));
  assert.equal(terms.size, 10);
  for (const name of [...terms, 'available', ...Object.keys(GRAPH_REASONS), ...Object.values(GRAPH_REASONS).flat()]) assert.ok(guide.includes(`\`${name}\``), name);
  for (const graph of ['core', 'links', 'source:<source>:<commit>', 'source-graph:<source>:<commit>', 'cited:<source>:<commit>']) assert.ok(guide.includes(`\`urn:division-ontology:${graph}\``), graph);
});

test('B8, B15: the steward and agent documents lead to the guide and say what registering publishes', () => {
  for (const path of ['README.md', 'GOVERNANCE.md']) assert.match(read(path), /docs\/source-graphs\.md/, path);
  assert.match(read('docs/agents-start-here.md'), /source-graphs\.md/);
  for (const path of ['AGENTS.md', 'GOVERNANCE.md', 'README.md']) assert.match(read(path), /knowledge graph[\s\S]{0,30}lines that graph cites/, path);
});
```

#### 7.2 `AGENTS.md`

```diff
--- a/AGENTS.md
+++ b/AGENTS.md
@@ -44,5 +44,5 @@
 4. Follow the Narrative and AI fingerprint PR rules below. A division steward approves the source registration. A person with App administration access adds the private repository to the sync App installation; the agent cannot grant itself this access.

-Registering or granting a source publishes all of its concepts and descriptions in `dist/` to everyone who can read this repository. Before onboarding a private repository, check this repository's visibility with `gh repo view <this repository's owner/name> --json visibility`. If it is private, get the source owner's confirmation that its ontology may be read by everyone with read access to this repository; if it is public, get their confirmation that its ontology may be public. Stop if you don't have it.
+Registering or granting a source publishes all of its concepts and descriptions, its knowledge graph and the lines that graph cites in `dist/` to everyone who can read this repository. Before onboarding a private repository, check this repository's visibility with `gh repo view <this repository's owner/name> --json visibility`. If it is private, get the source owner's confirmation that its ontology, knowledge graph and cited lines may be read by everyone with read access to this repository; if it is public, get their confirmation that they may be public. Stop if you don't have it.

 Usage evidence is a separate consent. Set `"publishUsage": true` on a registered source's `sources.json` entry only with the source owner's confirmation, in the same visibility terms, that its usage evidence (node labels, paths, line numbers and blob ids) may be read by everyone who can read this repository. Leave it out otherwise; usage is off by default. [The usage projection format](docs/usage-projection.md) describes what is published.
```

#### 7.3 `GOVERNANCE.md`

```diff
--- a/GOVERNANCE.md
+++ b/GOVERNANCE.md
@@ -29,5 +29,5 @@
 Build and check against clean source checkouts. Authored changes to the core, source list, links or policy need a reviewed PR. A scheduled or manually triggered sync proposes `dist/` in a separate generated-only PR. It merges automatically only after a trusted fresh build matches every output file and existing linked concepts retain their meaning-bearing statements. Changes to linked concepts wait for current division steward approval. If a source fails to build, the last published catalog remains intact and the sync run fails for investigation.

-The catalog records source commits so readers can judge freshness. The catalog publishes every concept and description of each registered or granted source to everyone who can read this repository, which is everyone when the repository is public. A private source may join only when its owner accepts that its ontology becomes readable by everyone who can read this repository. New private sources need an administrator to expand the reader App installation; source registration never gives the agent repository access by itself.
+The catalog records source commits so readers can judge freshness. The division publishes every concept and description of each registered or granted source, its knowledge graph and the lines that graph cites, to everyone who can read this repository, which is everyone when the repository is public. A private source may join only when its owner accepts that its ontology, knowledge graph and cited lines become readable by everyone who can read this repository. [Source graphs in the division repository](docs/source-graphs.md) says what is collected. New private sources need an administrator to expand the reader App installation; source registration never gives the agent repository access by itself.

 ## Usage
```

#### 7.4 `README.md`

```diff
--- a/README.md
+++ b/README.md
@@ -3,5 +3,5 @@
 A starter repository for a division to steward its shared vocabulary and publish a catalog of ontology concepts from its own participating repositories. The template starts with no registered sources or source links. The shared core includes the existing `StaffId` term.

-The shared vocabulary lives in [`core/ontology.ttl`](core/ontology.ttl). Each source remains authoritative for its local concepts. [`sources.json`](sources.json) names participating repositories; `links/` holds explicit relationships to shared terms. The generated [`dist/catalog.md`](dist/catalog.md) is the readable view. [`dist/catalog.json`](dist/catalog.json) is a structured catalog; [`dist/combined.nq`](dist/combined.nq) preserves every source triple in named graphs. Both record source provenance. `relationships/` holds the division's relationship master list; [`docs/relationships.md`](docs/relationships.md) is the relationship master list contract for the tools that read it.
+The shared vocabulary lives in [`core/ontology.ttl`](core/ontology.ttl). Each source remains authoritative for its local concepts. [`sources.json`](sources.json) names participating repositories; `links/` holds explicit relationships to shared terms. The generated [`dist/catalog.md`](dist/catalog.md) is the readable view. [`dist/catalog.json`](dist/catalog.json) is a structured catalog; [`dist/combined.nq`](dist/combined.nq) preserves every source ontology triple in named graphs, and [`dist/graphs.nq`](dist/graphs.nq) holds every source's knowledge graph with the lines it cites. All record source provenance. [Source graphs in the division repository](docs/source-graphs.md) describes the graphs and gives queries to start from. `relationships/` holds the division's relationship master list; [`docs/relationships.md`](docs/relationships.md) is the relationship master list contract for the tools that read it.

 Register your division’s source repositories in `sources.json` through the review process below.
@@ -138,5 +138,5 @@
 The division build validates the shared core and produces a combined catalog. Source repositories remain authoritative for their own ontologies. Making participating repositories’ ontology checkers consume a pinned division-core snapshot needs a later Ontology Kit integration; division validation currently runs here when this catalog is built.

-CI runs the code tests without cross-repository credentials. The scheduled sync uses a GitHub App to read private sources. Until the [App and branch-rule setup](docs/automation-setup.md) is complete, catalog refreshes remain manual and the existing owner review applies. The catalog includes every concept and description from each registered source, and everyone who can read this repository can read it. Registering a private repository makes its ontology readable by everyone who can read this repository, so register only sources whose owners accept that.
+CI runs the code tests without cross-repository credentials. The scheduled sync uses a GitHub App to read private sources. Until the [App and branch-rule setup](docs/automation-setup.md) is complete, catalog refreshes remain manual and the existing owner review applies. The catalog includes every concept and description from each registered source, with its knowledge graph and the lines that graph cites, and everyone who can read this repository can read them. Register a private repository only if its owner accepts that.

 The build also writes `dist/usage.json`, the usage evidence of the sources that opt in to publishing it. Usage is off by default; see [the usage projection format](docs/usage-projection.md).
```

#### 7.5 `docs/agents-start-here.md`

```diff
--- a/docs/agents-start-here.md
+++ b/docs/agents-start-here.md
@@ -97,4 +97,5 @@
 - [GOVERNANCE.md](../GOVERNANCE.md) — shared terms, sources, links, publication, and usage.
 - [The usage projection format](usage-projection.md) — `dist/usage.json`, which lists no usage until a source opts in.
+- [Source graphs in the division repository](source-graphs.md) — `dist/graphs.nq`, which holds every source's knowledge graph and the lines it cites.
 - [The automation setup](automation-setup.md) — App and branch-rule administration.
 - The workspace runbook (`docs/features/runtime-knowledge-workspace/05-runbook.md`) — only when the workspace was accepted.
```

#### 7.6 `docs/source-graphs.md` (new)

```markdown
# Source graphs in the division repository

Each time the division is built, it collects every source's knowledge graph, with the lines the graph cites, into `dist/graphs.nq`. You can answer questions about any source, and across sources, from a clone of the division repository. You need no access to the sources.

## Where things are

| File | What it holds |
| --- | --- |
| `dist/graphs.nq` | Every collected graph and its cited lines, as N-Quads. |
| `dist/combined.nq` | The shared core, each source's ontology and the reviewed links, as N-Quads. |
| `dist/catalog.json`, `dist/catalog.md` | Every source with its commit, its state and the status of its graph. |

Load both `.nq` files into any SPARQL 1.1 tool.

## Which graph a statement is in

The named graph says where a statement came from. `<source>` is the repository id with `/` written as `%2F`.

| Named graph | Statements |
| --- | --- |
| `urn:division-ontology:core` | The shared core. |
| `urn:division-ontology:links` | Reviewed links from a source's terms to shared terms. |
| `urn:division-ontology:source:<source>:<commit>` | The source's ontology, as the source wrote it. |
| `urn:division-ontology:source-graph:<source>:<commit>` | The source's knowledge graph, as the source wrote it. |
| `urn:division-ontology:cited:<source>:<commit>` | What the division added: cited lines and coverage. |

A source's ontology and graph always come from the same commit. A node's `denotes` is the source's own claim; only a reviewed link connects a source's term to a shared one.

## What the division adds

These terms are in the namespace `urn:division-ontology:term:`.

| Subject | Term | Value |
| --- | --- | --- |
| Evidence record | `citedText` | The cited lines, exactly as in the source file. |
| Evidence record | `coverageStatus` | `covered`, `unknown` or `excluded`: how the source marks the area the file is in. |
| Cited file | `path`, `blobId`, `lineCount` | The file's path, Git blob id and number of lines at the commit. |
| Cited file | `pageHeader` | For an exported page, its front matter with every line except its title and address left empty. |
| Binding evidence | `path`, `startLine`, `endLine`, `blobId`, `citedText` | Lines that a reviewed C4 binding cites. |
| Source | `evidenceSelectors`, `relationshipNames` | Configuration that workspace snapshots need. |

Only cited lines are collected, not whole files. The build checks each blob id and line range against the whole file before it takes the lines. The blob id identifies the source's file, so use it to match a surviving copy of that file.

## Graph status

| Status | Reason | Meaning |
| --- | --- | --- |
| `available` | | The graph was collected. |
| `unavailable` | `graph-not-enabled` | The source has no knowledge graph turned on. |
| `unavailable` | `graph-absent` | The graph is turned on, but its folder is empty or missing at this commit. |
| `unavailable` | `graph-not-collected` | The source was last published before graphs were collected and has not been read since. |
| `invalid` | `graph-invalid` | The graph failed validation. The detail says why. |

A missing or invalid graph never stops the source's ontology from being published. No older graph stands in for an invalid one. The next build after the graph is fixed collects it again.

A `stale` source is a granted source whose last import failed or whose access was removed. It keeps its last published ontology, graph and cited lines.
```

### Steps

- [ ] **Step 1:** Write the test files above. Run `node --test test/source-graph-docs.test.mjs`. Expected: FAIL, because `docs/source-graphs.md` does not exist.
- [ ] **Step 2:** Write the code. Run the same command. Expected: PASS.
- [ ] **Step 3:** Review the staged diff, then commit `docs: say where source graphs are and what registering publishes` and push.

---

## Task 8: Fixture divisions publish collected graphs (Q1)

The pilot, confluence, meaning and paging fixtures write their catalogs by hand. `publishCollected` adds what a build would: each source's `graph` status, and `dist/graphs.nq`. The representative fixture already runs the real build, and commits `graphs.nq` because snapshots will need it.

`compare.mjs` is the proof for Task 9. It replaces every 40 or 64 digit hex value and requires the rest to be equal, and it requires each old value to map to one new value, and back.

### Files

#### 8.1 `test/collected-graphs-nothing-lost.test.mjs` (new)

```js
import test from 'node:test';
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { mkdtempSync, readFileSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { Parser } from 'n3';
import { collectedStatements, parseGraphs, readCited } from '../src/collected-graph-format.mjs';
import { withPilotFixture } from './fixtures/c4/fixture-repos.mjs';
import { withConfluenceFixture } from './fixtures/impact/confluence-repos.mjs';
import { withMeaningFixture } from './fixtures/impact/meaning-repos.mjs';
import { withPagingFixture } from './fixtures/impact/paging-repos.mjs';
import { PROFILES } from './fixtures/representative/demo-profile.mjs';
import { setup } from './fixtures/representative/setup.mjs';

const KIT = 'https://ontology-kit.dev/schema#';
const git = (cwd, ...args) => execFileSync('git', args, { cwd, encoding: 'utf8', maxBuffer: 1 << 28 });
const statements = (quads) => [...new Set(quads.map((item) => JSON.stringify([item.subject.id, item.predicate.id, item.object.id])))].sort();

const withProfile = (profile) => async (run) => {
  const directory = mkdtempSync(join(tmpdir(), 'nothing-lost-'));
  try { await run(await setup(join(directory, 'fixture'), { profile })); } finally { rmSync(directory, { recursive: true, force: true }); }
};
const fixtures = { pilot: withPilotFixture, confluence: withConfluenceFixture, meaning: withMeaningFixture, paging: withPagingFixture,
  ...Object.fromEntries(PROFILES.map((profile) => [`representative ${profile}`, withProfile(profile)])) };

// Reads the source with git and n3 alone, so the comparison does not depend on the collector.
for (const [name, withFixture] of Object.entries(fixtures)) {
  test(`Q1: nothing is lost from the ${name} sources`, () => withFixture(async ({ divisionRoot, checkouts }) => {
    const graphs = parseGraphs(readFileSync(join(divisionRoot, 'dist/graphs.nq'), 'utf8'));
    for (const { id, commit } of JSON.parse(readFileSync(join(divisionRoot, 'dist/catalog.json'), 'utf8')).sources) {
      const checkout = checkouts.get(id), show = (path) => git(checkout, 'show', `${commit}:${path}`);
      const original = git(checkout, 'ls-tree', '-r', '--name-only', commit, '--', 'graph').split('\n').filter((path) => path.endsWith('.ttl')).flatMap((path) => new Parser().parse(show(path)));
      const collected = collectedStatements(graphs, id, commit), { evidence } = readCited(collected.cited);
      assert.deepEqual(statements(collected.statements), statements(original), id);
      const value = (subject, term) => original.find((item) => item.subject.value === subject && item.predicate.value === KIT + term).object.value;
      const records = original.filter((item) => item.object.value === `${KIT}GraphEvidence`).map((item) => item.subject.value);
      assert.deepEqual([...evidence.keys()].sort(), [...new Set(records)].sort(), id);
      for (const record of records) assert.equal(evidence.get(record).citedText, show(value(record, 'path')).split('\n').slice(value(record, 'startLine') - 1, value(record, 'endLine')).join('\n'), record);
    }
  }));
}
```

#### 8.2 `test/fixtures/c4/fixture-repos.mjs`

```diff
--- a/test/fixtures/c4/fixture-repos.mjs
+++ b/test/fixtures/c4/fixture-repos.mjs
@@ -4,4 +4,5 @@
 import {execFileSync} from 'node:child_process';
 import {Writer, DataFactory} from 'n3';
+import {publishCollected} from '../collected.mjs';
 const {namedNode, literal, quad}=DataFactory;
 const K='https://ontology-kit.dev/schema#', RDF='http://www.w3.org/1999/02/22-rdf-syntax-ns#', RDFS='http://www.w3.org/2000/01/rdf-schema#';
@@ -45,4 +46,5 @@
     put(divisionRoot,'c4/mappings.json',JSON.stringify({schemaVersion:1,mappings:[mapping,...additional]}));
     put(divisionRoot,'c4/bindings.json',JSON.stringify({schemaVersion:1,bindings:[binding]}));
+    await publishCollected(divisionRoot,new Map(sources));
     const catalogCommit=commit(divisionRoot,'catalog');
     await run({divisionRoot,catalogCommit,registryCommit:catalogCommit,checkouts:new Map(sources),sourceCommits,keys,codeSupplement:()=>({sourceId:'fixture/Alpha',path:'src/app.ts',startLine:1,endLine:1,blobId:git(alpha,'hash-object','src/app.ts'),component:keys.alphaComponent,reason:'Inspected code',role:'implementation'}),outputDir:join(root,'output'),writeDivision:(p,d)=>put(divisionRoot,p,d),readDivision:p=>readFileSync(join(divisionRoot,p),'utf8'),commitDivision:m=>commit(divisionRoot,m),readSource:(id,p)=>readFileSync(join(new Map(sources).get(id),p),'utf8'),writeSource:(id,p,d)=>put(new Map(sources).get(id),p,d),commitSource:(id,m)=>commit(new Map(sources).get(id),m)});
```

#### 8.3 `test/fixtures/collected.mjs` (new)

```js
import { existsSync, readFileSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { GRAPHS_FILE, renderGraphs } from '../../src/collected-graph-format.mjs';
import { collectSourceGraph, readBindingEvidence } from '../../src/collected-graphs.mjs';

/** Collects the graphs of a fixture division whose catalog is written by hand, as the build would. Commit afterwards. */
export async function publishCollected(divisionRoot, checkouts) {
  const path = join(divisionRoot, 'dist/catalog.json'), catalog = JSON.parse(readFileSync(path, 'utf8'));
  const bindingEvidence = existsSync(join(divisionRoot, 'c4')) ? readBindingEvidence(divisionRoot) : [];
  const entries = catalog.sources.map(({ id, commit, origin = 'registered' }) =>
    ({ id, commit, ...collectSourceGraph({ id, origin, checkout: checkouts.get(id), commit, bindingEvidence }) }));
  catalog.sources = catalog.sources.map((source, index) => ({ ...source, graph: entries[index].state }));
  writeFileSync(path, JSON.stringify(catalog));
  writeFileSync(join(divisionRoot, 'dist', GRAPHS_FILE), await renderGraphs(entries));
}
```

#### 8.4 `test/fixtures/impact/confluence-repos.mjs`

```diff
--- a/test/fixtures/impact/confluence-repos.mjs
+++ b/test/fixtures/impact/confluence-repos.mjs
@@ -5,4 +5,5 @@
 import { createHash } from 'node:crypto';
 import { Writer, DataFactory } from 'n3';
+import { publishCollected } from '../collected.mjs';
 const { namedNode, literal, quad } = DataFactory;
 const K = 'https://ontology-kit.dev/schema#';
@@ -208,4 +209,6 @@
     put(divisionRoot, 'c4/bindings.json', JSON.stringify({ schemaVersion: 1, bindings: [] }));

+    const checkouts = new Map([['fixture/policies', policies], ['fixture/operations', operations]]);
+    await publishCollected(divisionRoot, checkouts);
     const catalogCommit = commit(divisionRoot, 'catalog');

@@ -229,5 +232,5 @@
       catalogCommit,
       registryCommit: catalogCommit,
-      checkouts: new Map([['fixture/policies', policies], ['fixture/operations', operations]]),
+      checkouts,
       keys,
       outputDir: join(root, 'output'),
```

#### 8.5 `test/fixtures/impact/meaning-repos.mjs`

```diff
--- a/test/fixtures/impact/meaning-repos.mjs
+++ b/test/fixtures/impact/meaning-repos.mjs
@@ -7,4 +7,5 @@
 import { createHash } from 'node:crypto';
 import { Writer, DataFactory } from 'n3';
+import { publishCollected } from '../collected.mjs';
 const { namedNode, literal, quad } = DataFactory;
 const K = 'https://ontology-kit.dev/schema#';
@@ -95,5 +96,10 @@
     const catalog = linked => JSON.stringify({ schemaVersion: 1, sources: sources.map(([id, commit]) => ({ id, commit })),
       concepts, relations: [], links: linked });
-    put(divisionRoot, 'dist/catalog.json', catalog(links));
+    const checkouts = new Map([['fixture/claims', claims], ['fixture/ledger', ledger]]);
+    const publish = async linked => {
+      put(divisionRoot, 'dist/catalog.json', catalog(linked));
+      await publishCollected(divisionRoot, checkouts);
+    };
+    await publish(links);
     put(divisionRoot, 'c4/mappings.json', JSON.stringify({ schemaVersion: 1, mappings: [] }));
     put(divisionRoot, 'c4/bindings.json', JSON.stringify({ schemaVersion: 1, bindings: [] }));
@@ -105,5 +111,5 @@
     const catalogCommit = commit(divisionRoot, 'catalog with master list');

-    put(divisionRoot, 'dist/catalog.json', catalog(links.filter(l => l.source !== 'fixture/claims')));
+    await publish(links.filter(l => l.source !== 'fixture/claims'));
     const unlinkedCommit = commit(divisionRoot, 'remove the claims link');

@@ -112,11 +118,10 @@

     git(divisionRoot, 'restore', '--source', catalogCommit, '--', 'relationships/master-list.json');
-    put(divisionRoot, 'dist/catalog.json', catalog(links.map(link =>
-      link.source === 'fixture/ledger' ? { ...link, relation: 'specializes' } : link)));
+    await publish(links.map(link => link.source === 'fixture/ledger' ? { ...link, relation: 'specializes' } : link));
     const specializedCommit = commit(divisionRoot, 'link the ledger as a specialization');

     await run({
       divisionRoot, catalogCommit, registryCommit: catalogCommit, unlinkedCommit, specializedCommit, corruptCommit,
-      checkouts: new Map([['fixture/claims', claims], ['fixture/ledger', ledger]]),
+      checkouts,
       keys: {
         claim: { sourceId: 'fixture/claims', nodeIri: C + 'claim' },
```

#### 8.6 `test/fixtures/impact/paging-repos.mjs`

```diff
--- a/test/fixtures/impact/paging-repos.mjs
+++ b/test/fixtures/impact/paging-repos.mjs
@@ -7,4 +7,5 @@
 import { createHash } from 'node:crypto';
 import { Writer, DataFactory } from 'n3';
+import { publishCollected } from '../collected.mjs';
 const { namedNode, literal, quad } = DataFactory;
 const K = 'https://ontology-kit.dev/schema#';
@@ -116,8 +117,10 @@
     put(divisionRoot, 'c4/mappings.json', JSON.stringify({ schemaVersion: 1, mappings: [] }));
     put(divisionRoot, 'c4/bindings.json', JSON.stringify({ schemaVersion: 1, bindings: [] }));
+    const checkouts = new Map([['fixture/paging', claims]]);
+    await publishCollected(divisionRoot, checkouts);
     const catalogCommit = commit(divisionRoot, 'catalog');

     await run({ divisionRoot, catalogCommit, registryCommit: catalogCommit,
-      checkouts: new Map([['fixture/paging', claims]]), outputDir: join(root, 'output') });
+      checkouts, outputDir: join(root, 'output') });
   } finally {
     rmSync(root, { recursive: true, force: true });
```

#### 8.7 `test/impact-corpus/compare.mjs` (new)

```js
// Proves that the recorded corpus differs from a Git revision only in identities: commits, blob ids and digests.
//   node test/impact-corpus/compare.mjs <revision>
// With --rewrite <file>, also replaces the old identities in a stored input, such as the pilot's schema 1 record.
import { execFileSync } from 'node:child_process';
import { existsSync, readFileSync, writeFileSync } from 'node:fs';

const [revision, flag, stored] = process.argv.slice(2);
if (!revision || (flag && (flag !== '--rewrite' || !stored))) throw new Error('usage: node test/impact-corpus/compare.mjs <revision> [--rewrite <file>]');
const git = (...args) => execFileSync('git', args, { encoding: 'utf8', maxBuffer: 1 << 28 });
const IDENTITY = /\b(?:[0-9a-f]{64}|[0-9a-f]{40})\b/g;
const files = (text) => text.split('\n').filter((path) => /^test\/impact-corpus\/[^/]+\/(?:expected|inputs)\/|\/steps\.json$/.test(path));
const before = files(git('ls-tree', '-r', '--name-only', revision, 'test/impact-corpus')), after = files(git('ls-files', '--cached', '--others', '--exclude-standard', 'test/impact-corpus')).filter((path) => existsSync(path));
const problems = [], forward = new Map(), backward = new Map();
for (const path of new Set([...before, ...after])) {
  if (!before.includes(path) || !after.includes(path)) { problems.push(`${path}: ${before.includes(path) ? 'removed' : 'added'}`); continue; }
  const old = git('show', `${revision}:${path}`), now = readFileSync(path, 'utf8');
  if (old.replace(IDENTITY, '#') !== now.replace(IDENTITY, '#')) { problems.push(`${path}: differs in more than identities`); continue; }
  const next = now.match(IDENTITY) ?? [];
  (old.match(IDENTITY) ?? []).forEach((value, index) => {
    for (const [map, from, to] of [[forward, value, next[index]], [backward, next[index], value]]) {
      if (!map.has(from)) map.set(from, to);
      else if (map.get(from) !== to) problems.push(`${path}: ${from} maps to both ${map.get(from)} and ${to}`);
    }
  });
}
const changed = [...forward].filter(([from, to]) => from !== to);
console.log(`${after.length} files, ${forward.size} identities, ${changed.length} changed`);
for (const problem of problems) console.log(problem);
if (stored) writeFileSync(stored, readFileSync(stored, 'utf8').replace(IDENTITY, (value) => forward.get(value) ?? value));
process.exitCode = problems.length ? 1 : 0;
```

### Steps

- [ ] **Step 1:** Write `test/collected-graphs-nothing-lost.test.mjs`. Run `node --test test/collected-graphs-nothing-lost.test.mjs`. Expected: FAIL for pilot, confluence, meaning and paging, because their divisions have no `dist/graphs.nq`.
- [ ] **Step 2:** Write `test/fixtures/collected.mjs`, change the four fixtures, and write `compare.mjs`. Run the test again. Expected: PASS.
- [ ] **Step 3:** Review the staged diff, then commit `test: publish collected graphs in the impact fixtures` and push. The five `B37 baseline` corpus tests fail until Task 9, so go straight on to it.

---

## Task 9: Re-record the impact corpus once

Every fixture division's commit has changed, and those commits and digests are in the recorded outputs. Nothing else in them may change. B37 allows this change because the catalog's published fields changed (ADR 0065).

The pilot also stores a schema 1 assessment that pins the old commit. The first capture therefore records step 15 as a `snapshot mismatch`. `--rewrite` replaces the old identities in that record, and the pilot is captured again (review focus 1).

### Files

#### 9.1 `runtime/RuntimeKnowledge.Tests/Impact/SchemaOneDigestTests.cs`

```diff
--- a/runtime/RuntimeKnowledge.Tests/Impact/SchemaOneDigestTests.cs
+++ b/runtime/RuntimeKnowledge.Tests/Impact/SchemaOneDigestTests.cs
@@ -11,5 +11,5 @@
 {
     // The digest the Node pilot printed for this record: sha256 of its canonical JSON and a newline.
-    private const string PilotDigest = "107de59f11e60f2cc46e8e8449193671e18e607a0f433f3d8aa1a25171fb6d90";
+    private const string PilotDigest = "c56d8c26084cf900e5ccbcbc01a333a42e121d2c310e358fa2814f5d717ce530";

     [Fact]
```

### Steps

- [ ] **Step 1:** Check that the work tree is clean, then capture every scenario:

  ```bash
  rm -rf .cache/impact-cli && npm run impact:build
  ```

  ```bash
  node test/impact-corpus/capture.mjs
  ```

- [ ] **Step 2:** Replace the identities in the stored record. Expected: `pilot/expected/015/assessment.md: removed` and `pilot/steps.json: differs in more than identities`, with a few lines about `pilot/inputs/015`, and exit code 1. Any other path in the list is a defect.

  ```bash
  node test/impact-corpus/compare.mjs HEAD --rewrite test/impact-corpus/pilot/fixtures/assessment-v1.json
  ```

- [ ] **Step 3:** Capture the pilot again, and export the bundles from an empty folder:

  ```bash
  node test/impact-corpus/capture.mjs pilot
  ```

  ```bash
  rm -r test/impact-corpus/objects && node test/impact-corpus/export-bundles.mjs
  ```

- [ ] **Step 4:** Prove it. Expected: `71 files, 89 identities, 46 changed`, no other line, and exit code 0.

  ```bash
  node test/impact-corpus/compare.mjs HEAD
  ```

- [ ] **Step 5:** Compute the record's digest without the engine, and put it in `SchemaOneDigestTests.cs` as shown above. Expected: `c56d8c26084cf900e5ccbcbc01a333a42e121d2c310e358fa2814f5d717ce530`.

  ```bash
  node --input-type=module -e "import {viewDigest} from './test/fixtures/c4/digest.mjs'; import {readFileSync} from 'node:fs'; console.log(viewDigest(JSON.parse(readFileSync('test/impact-corpus/pilot/fixtures/assessment-v1.json'))));"
  ```

- [ ] **Step 6:** Run `node --test test/impact-corpus.test.mjs`. Expected: PASS. In `runtime/`, run `dotnet test RuntimeKnowledge.Tests --filter "FullyQualifiedName~Conformance|FullyQualifiedName~SchemaOne|FullyQualifiedName~Impact.ImpactModel"`. Expected: PASS. No database is needed.
- [ ] **Step 7:** Read the whole `git diff test/impact-corpus`, then commit `test: re-record the impact corpus for the new catalog fields (B37)` on its own and push.

---

**I1 boundary.** Run `npm test` once, and fix anything that fails before going on. Post the increment handoff with `node scripts/feature.mjs handoff --feature 478 --body-file <file>`, naming I1 as done, its behaviour ids (B1, B2, B3, B4, B5, B9, B10, B17, B18, B19) and I2 as next. Then go straight on to the next increment.
