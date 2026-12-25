# I2. Snapshots from the division repository: detailed implementation plan

**Inputs:**
- [Behaviours](../../features/publish-full-source-graphs/02-behaviours.md). Delivered here: B11, B12, B13 and B14. Quality attributes respected: Q2.
- [Architecture](../../features/publish-full-source-graphs/03-architecture.md) and ADRs [0065](../../adr/0065-collect-source-graphs-and-cited-lines-in-dist-graphs-nq.md) to [0068](../../adr/0068-retire-sources-by-a-list-in-sources-json.md).
- [Task overview](../../superpowers/plans/publish-full-source-graphs/plan.md): read its Global constraints and Review focus first.

**Branch:** `feature/publish-full-source-graphs/dev-build`. **Start:** the I1 handoff is posted on #478.

**What works at the end:** a workspace is published from a clone of the division repository, the C4 commands need no source checkout, and one uncovered citation or one broken graph no longer stops a snapshot. This answers #477.

**How to read the files:** a new file is shown whole. A `diff` block shows the change to an existing file: apply the lines marked `+` and `-` where the lines around them match. Never stage `dist/`. The code below was run before this plan was written, and each task's own tests passed at that task. The full suite runs once, at the end of the increment.

In a linked worktree, `git add` can hang on this machine. If it does, export `GIT_CONFIG_COUNT=1 GIT_CONFIG_KEY_0=core.fsmonitor GIT_CONFIG_VALUE_0=false` first.

---

## Task 10: Build snapshots from the division repository alone (B11, B12, B13, B14)

`loadSnapshot` reads `catalog.json`, `sources.json`, `division.json` and `graphs.nq` at one commit. Two sets of evidence prove B12: the demo snapshot equals the Task 1 recording, and the corpus stays byte-identical without being touched.

- `citedExtract` writes as many lines as the source file has. The page header goes in first and the cited lines on top, so a cited line is never blanked.
- `allowUncoveredEvidence` is removed. Uncovered evidence is kept for every caller, as ADR 0067 decided, and `coverageGaps` reports it once for each cited range.
- A gap's `reason` carries the file, lines and area status, because the workspace shows only a gap's code and reason (review focus 2).
- `validateIdentity` looks for the binding's exact range among the lines the build verified and collected.
- `readInspectedFiles` is the only code that still opens a source checkout (review focus 4). A `--checkout` that no inspected file needs is ignored, so existing command lines keep working and the corpus's recorded arguments do not change.
- The pilot fixture's `publishDivision` collects and then commits. Tests that change a source use it in place of `commitDivision`.

### Files

#### 10.1 `test/snapshot-from-division.test.mjs` (new)

```js
import test from 'node:test';
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { gunzipSync } from 'node:zlib';
import { citedExtract } from '../src/c4/extract.mjs';
import { loadSnapshot } from '../src/c4/snapshot.mjs';
import { buildBundle } from '../src/workspace/bundle.mjs';
import { snapshotContent } from './fixtures/before-source-graphs/content.mjs';
import { pinGitEnvironment } from './fixtures/deterministic-git.mjs';
import { createFixtureDivision } from './fixtures/onboarding/fixture-division.mjs';
import { setup } from './fixtures/representative/setup.mjs';
import { blobId, usageGraphFiles } from './fixtures/usage/source-graph.mjs';

const ID = 'example/booking', OTHER = 'example/other';
const git = (cwd, ...args) => execFileSync('git', args, { cwd, encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] }).trim();
const read = (bundle, role) => JSON.parse(bundle.blobs.get(bundle.manifest.files.find((file) => file.role === role).sha256));

// Builds and commits a division, deletes every source repository, and gives the commit to the test.
async function published(files, run, { uncommitted = [] } = {}) {
  const division = createFixtureDivision();
  try {
    division.addSource(ID, { namespace: 'https://example.test/example-booking#' }); division.commitSource(ID, files); division.register(ID);
    division.addSource(OTHER); division.register(OTHER);
    await division.run('build', { log: () => {} });
    rmSync(join(division.root, 'sources'), { recursive: true });
    for (const path of uncommitted) rmSync(join(division.root, path));
    git(division.root, 'init', '-q', '-b', 'main');
    git(division.root, 'add', '-A');
    git(division.root, '-c', 'user.name=Test', '-c', 'user.email=test@example.invalid', 'commit', '-qm', 'division');
    await run({ divisionRoot: division.root, catalogCommit: git(division.root, 'rev-parse', 'HEAD') });
  } finally { division.cleanup(); }
}

test('B11, B12: the demo snapshot, built with every source deleted, holds what the earlier release built from checkouts', async () => {
  pinGitEnvironment();
  const before = JSON.parse(gunzipSync(readFileSync(new URL('./fixtures/before-source-graphs/demo.json.gz', import.meta.url))));
  const directory = mkdtempSync(join(tmpdir(), 'snapshot-division-'));
  try {
    const { divisionRoot, commit, checkouts } = await setup(join(directory, 'demo'), { profile: 'demo' });
    for (const checkout of checkouts.values()) rmSync(checkout, { recursive: true });
    const bundle = buildBundle({ divisionRoot, catalogCommit: commit, registryCommit: commit });
    assert.deepEqual(snapshotContent(bundle), before.snapshot);
    assert.deepEqual([...new Set(bundle.manifest.files.map((file) => file.role))].sort(), ['c4Registry', 'catalog', 'graphEvidence', 'impactInput', 'nquads', 'projection', 'sourceInventory']);
  } finally { rmSync(directory, { recursive: true, force: true }); }
});

test('B12: an extract has the source file\'s lines where they are cited, and nothing elsewhere', async () => {
  const files = usageGraphFiles();
  const cases = {
    'src/orders-api.ts': 'one\r\ntwo\r\nthree\r\nfour\r\n',
    'src/no-final-newline.ts': 'export const one = 1;\nexport const two = 2;',
    'docs/adr/0001-use-postgresql.md': '---\ntitle: "Use PostgreSQL"\nspace: secret\nconfluence_url: https://c.test/1\n---\nbody\nuncited\n',
    'docs/adr/0002-try-a-queue.md': '---\nspace: secret\n---\ncited\nuncited\n',
  };
  let graph = files['graph/graph.ttl'];
  for (const [path, text] of Object.entries(cases)) { graph = graph.replaceAll(blobId(files[path]), blobId(text)); files[path] = text; }
  graph = graph.replace(/(:e-adr-1 [^;]*;[^;]*; kit:startLine )1( ; kit:endLine )3/, '$14$26').replace(/(:e-adr-2 [^;]*;[^;]*; kit:startLine )1( ; kit:endLine )3/, '$14$24');
  await published({ ...files, 'graph/graph.ttl': graph }, (input) => {
    const source = loadSnapshot(input).sources.get(ID), extract = (path) => citedExtract(source, path).toString();
    assert.equal(extract('src/orders-api.ts'), 'one\r\ntwo\r\nthree\r\n\n', 'CRLF is kept, line 4 is empty');
    assert.equal(extract('src/no-final-newline.ts'), '\nexport const two = 2;\n');
    assert.equal(extract('docs/adr/0001-use-postgresql.md'), '---\ntitle: "Use PostgreSQL"\n\nconfluence_url: https://c.test/1\n---\nbody\n\n', 'cited front matter and body');
    assert.equal(extract('docs/adr/0002-try-a-queue.md'), '---\n\n---\ncited\n\n', 'a page without a title or address');
    assert.throws(() => citedExtract(source, 'vendor/lib.ts'), /no lines of vendor\/lib\.ts were collected/);
  });
});

test('B13: a source whose graph is invalid or missing appears as a gap, with its ontology', async () => {
  await published({ ...usageGraphFiles(), 'graph/graph.ttl': 'not turtle' }, (input) => {
    const bundle = buildBundle(input), projection = read(bundle, 'projection');
    assert.deepEqual(bundle.manifest.sources.map((source) => [source.id, source.graphStatus, source.graphSchemaVersion]), [[ID, 'unavailable', null], [OTHER, 'unavailable', null]]);
    assert.deepEqual(projection.gaps.map((gap) => [gap.code, gap.sourceId]), [['graph-unavailable', ID], ['graph-unavailable', OTHER]]);
    assert.match(projection.gaps[0].reason, /^Source graph is invalid: invalid Turtle in graph\/graph\.ttl/);
    assert.equal(projection.gaps[1].reason, 'Source graph not enabled');
    assert.ok(projection.entities.some((entity) => entity.key.sourceId === ID && entity.key.kind === 'concept'));
  });
});

test('B14: evidence outside covered areas no longer stops a snapshot, and its gap says where it is', async () => {
  await published(usageGraphFiles({ uncoveredEvidence: true }), (input) => {
    const projection = read(buildBundle(input), 'projection');
    assert.deepEqual(projection.gaps.filter((gap) => gap.code === 'evidence-uncovered').map(({ sourceId, reason }) => [sourceId, reason]),
      [[ID, 'vendor/lib.ts lines 1-1 are cited from an area marked excluded: third-party code']]);
    assert.ok(projection.edges.some((edge) => edge.key.identifier.endsWith('#a-vendored')), 'the claim itself is published');
  });
});

test('ADR 0067: a division commit from before the feature is refused with what to do', async () => {
  await published(usageGraphFiles(), (input) => assert.throws(() => loadSnapshot(input), /published before source graphs were collected; run the catalog sync/), { uncommitted: ['dist/graphs.nq'] });
});

test('a collected graph edited by hand is refused, naming the source', async () => {
  await published(usageGraphFiles(), ({ divisionRoot, catalogCommit }) => {
    const path = join(divisionRoot, 'dist/graphs.nq');
    writeFileSync(path, readFileSync(path, 'utf8').replaceAll('schemaVersion> "2"', 'schemaVersion> "9"'));
    git(divisionRoot, '-c', 'user.name=Test', '-c', 'user.email=test@example.invalid', 'commit', '-qam', 'tamper');
    assert.throws(() => loadSnapshot({ divisionRoot, catalogCommit: git(divisionRoot, 'rev-parse', 'HEAD') }), /example\/booking: collected graph in dist\/graphs\.nq is not valid: invalid graph schema version/);
    assert.ok(loadSnapshot({ divisionRoot, catalogCommit }));
  });
});
```

#### 10.2 `test/acceptance/relationships.test.mjs`

```diff
--- a/test/acceptance/relationships.test.mjs
+++ b/test/acceptance/relationships.test.mjs
@@ -80,5 +80,5 @@
 const steps = (result) => result.paths.flatMap((path) => path.steps).filter((step) => step.type === 'assertion');

-function fixtureDivision(f, { list, alphaDeclaration, granted } = {}) {
+async function fixtureDivision(f, { list, alphaDeclaration, granted } = {}) {
   f.writeDivision('division.json', JSON.stringify({ namespace: DIV, stewards: ['steward-one'] }));
   const manifest = JSON.parse(f.readDivision('sources.json'));
@@ -94,5 +94,5 @@
     f.writeDivision('dist/catalog.json', JSON.stringify(catalog));
   }
-  return f.commitDivision('fixture division');
+  return f.publishDivision('fixture division');
 }

@@ -119,5 +119,5 @@
   const none = await paths(f, f.catalogCommit);
   assert.equal(gaps(none, 'no-relationship-master-list').length, 1, 'with no list the previous behaviour applies');
-  const commit = fixtureDivision(f, { list: [fixtureEntry('contains', 'subject-to-object', { alternativeIris: [KIT + 'contains'] }), fixtureEntry('communicates-with', 'both', { alternativeIris: [KIT + 'communicates-with'] })] });
+  const commit = await fixtureDivision(f, { list: [fixtureEntry('contains', 'subject-to-object', { alternativeIris: [KIT + 'contains'] }), fixtureEntry('communicates-with', 'both', { alternativeIris: [KIT + 'communicates-with'] })] });
   const listed = await paths(f, commit);
   assert.deepEqual(listed.masterList, { status: 'listed', catalogCommit: commit, sha256: createHash('sha256').update(f.readDivision(LIST)).digest('hex') });
@@ -146,14 +146,14 @@
 test('B5: a claim resolves by IRI, alternative IRI or declared exact name, and nothing else', async () => withPilotFixture(async (f) => {
   const unlisted = (result) => gaps(result, 'unlisted-relationship').map((g) => g.relationship);
-  const alternative = await paths(f, fixtureDivision(f, { list: [fixtureEntry('contains', 'subject-to-object', { alternativeIris: [KIT + 'contains'] })] }));
+  const alternative = await paths(f, await fixtureDivision(f, { list: [fixtureEntry('contains', 'subject-to-object', { alternativeIris: [KIT + 'contains'] })] }));
   assert.ok(steps(alternative).length > 0 && !unlisted(alternative).includes(KIT + 'contains'), 'alternative IRI resolves');
   const names = [fixtureEntry('contains', 'subject-to-object'), fixtureEntry('communicates-with', 'none')];
-  const declared = await paths(f, fixtureDivision(f, { list: names, alphaDeclaration: [{ division: DIV, namespace: KIT }] }));
+  const declared = await paths(f, await fixtureDivision(f, { list: names, alphaDeclaration: [{ division: DIV, namespace: KIT }] }));
   assert.deepEqual(unlisted(declared), [], 'declared namespace plus exact name resolves');
-  const undeclared = await paths(f, fixtureDivision(f, { list: names, alphaDeclaration: null }));
+  const undeclared = await paths(f, await fixtureDivision(f, { list: names, alphaDeclaration: null }));
   assert.ok(unlisted(undeclared).includes(KIT + 'contains'), 'a matching name alone never resolves');
-  const otherDivision = await paths(f, fixtureDivision(f, { list: names, alphaDeclaration: [{ division: 'https://other.test/division#', namespace: KIT }] }));
+  const otherDivision = await paths(f, await fixtureDivision(f, { list: names, alphaDeclaration: [{ division: 'https://other.test/division#', namespace: KIT }] }));
   assert.ok(unlisted(otherDivision).includes(KIT + 'contains'), 'a declaration for another division does not count');
-  const wrongCase = await paths(f, fixtureDivision(f, { list: [fixtureEntry('Contains', 'subject-to-object')], alphaDeclaration: [{ division: DIV, namespace: KIT }] }));
+  const wrongCase = await paths(f, await fixtureDivision(f, { list: [fixtureEntry('Contains', 'subject-to-object')], alphaDeclaration: [{ division: DIV, namespace: KIT }] }));
   assert.ok(unlisted(wrongCase).includes(KIT + 'contains'), 'names match case-sensitively');
 }));
@@ -169,7 +169,7 @@
   await withPilotFixture(async (f) => {
     const list = [fixtureEntry('contains', 'subject-to-object'), fixtureEntry('communicates-with', 'both')];
-    const valid = await paths(f, fixtureDivision(f, { list, granted: JSON.stringify({ schemaVersion: 1, relationshipNames: [{ division: DIV, namespace: KIT }] }) }));
+    const valid = await paths(f, await fixtureDivision(f, { list, granted: JSON.stringify({ schemaVersion: 1, relationshipNames: [{ division: DIV, namespace: KIT }] }) }));
     assert.deepEqual(gaps(valid, 'invalid-relationship-declaration'), []);
-    const invalid = await paths(f, fixtureDivision(f, { list, granted: '{ not json' }));
+    const invalid = await paths(f, await fixtureDivision(f, { list, granted: '{ not json' }));
     assert.deepEqual(gaps(invalid, 'invalid-relationship-declaration').map((g) => g.sourceId), ['fixture/Beta']);
   });
@@ -322,5 +322,5 @@

 test('B20: a retired relationship is still followed, with one retired-relationship gap', async () => withPilotFixture(async (f) => {
-  const commit = fixtureDivision(f, { list: [
+  const commit = await fixtureDivision(f, { list: [
     fixtureEntry('contains', 'subject-to-object', { status: 'retired', alternativeIris: [KIT + 'contains'], replacedBy: 'has-part' }),
     fixtureEntry('has-part', 'subject-to-object'),
@@ -354,5 +354,5 @@
   const testOnly = await paths(f, f.commitDivision('test list only'));
   assert.equal(gaps(testOnly, 'no-relationship-master-list').length, 1);
-  const both = await paths(f, fixtureDivision(f, { list: [fixtureEntry('contains', 'both', { alternativeIris: [KIT + 'contains'] })] }));
+  const both = await paths(f, await fixtureDivision(f, { list: [fixtureEntry('contains', 'both', { alternativeIris: [KIT + 'contains'] })] }));
   assert.equal(both.masterList.sha256, createHash('sha256').update(f.readDivision(LIST)).digest('hex'));
 }));
```

#### 10.3 `test/c4-cli.test.mjs`

```diff
--- a/test/c4-cli.test.mjs
+++ b/test/c4-cli.test.mjs
@@ -30,5 +30,5 @@
  await withPilotFixture(async f=>{
   const id='fixture/Alpha';f.writeSource(id,'ontology.config.json',JSON.stringify({sourceGraph:{enabled:false}}));const newer=f.commitSource(id,'disable graph');
-  const catalog=JSON.parse(f.readDivision('dist/catalog.json'));catalog.sources[0].commit=newer;f.writeDivision('dist/catalog.json',JSON.stringify(catalog));const catalogCommit=f.commitDivision('new snapshot');
+  const catalog=JSON.parse(f.readDivision('dist/catalog.json'));catalog.sources[0].commit=newer;f.writeDivision('dist/catalog.json',JSON.stringify(catalog));const catalogCommit=await f.publishDivision('new snapshot');
   const common=['--catalog-commit',catalogCommit,'--registry-commit',f.registryCommit,...[...f.checkouts].flatMap(([name,path])=>['--checkout',`${name}=${path}`]),'--output',f.outputDir];
   assert.equal(await runC4Cli(['search',...common,'--query','unmatched'],{cwd:f.divisionRoot}),0);
@@ -130,2 +130,17 @@
  });
 });
+test('B11: every command runs without a source checkout, and an inspected file needs only its own source',async()=>{
+ await withPilotFixture(async f=>{
+  const base=['--catalog-commit',f.catalogCommit,'--registry-commit',f.registryCommit,'--output',f.outputDir],o={cwd:f.divisionRoot};
+  const at=key=>`${key.sourceId}=${key.nodeIri}`,errors=[],stderr={write:text=>errors.push(text)};
+  for(const args of [['search','--query','Alpha API'],['paths','--start',at(f.keys.alphaSystem)],['view','--level','context','--focus',at(f.keys.alphaSystem)]]) assert.equal(await runC4Cli([args[0],...base,...args.slice(1)],o),0);
+  const file=join(f.divisionRoot,'supplement.json');writeFileSync(file,JSON.stringify(f.codeSupplement()));
+  const view=['view',...base,'--level','code','--focus',at(f.keys.alphaComponent),'--supplement',file];
+  assert.equal(await runC4Cli(view,{...o,stderr}),1);
+  assert.match(errors.join(''),/inspecting src\/app\.ts needs --checkout fixture\/Alpha=\/absolute\/path/);
+  assert.equal(await runC4Cli([...view,'--checkout',`fixture/Alpha=${f.checkouts.get('fixture/Alpha')}`],o),0);
+  f.writeSource('fixture/Alpha','README.md','modified');
+  assert.equal(await runC4Cli([...view,'--checkout',`fixture/Alpha=${f.checkouts.get('fixture/Alpha')}`],{...o,stderr}),1);
+  assert.match(errors.join(''),/dirty checkout/);
+ });
+});
```

#### 10.4 `test/c4-design-records.test.mjs`

```diff
--- a/test/c4-design-records.test.mjs
+++ b/test/c4-design-records.test.mjs
@@ -4,4 +4,5 @@
 import { withPilotFixture } from './fixtures/c4/fixture-repos.mjs';
 import { loadSnapshot } from '../src/c4/snapshot.mjs';
+import { loadSourceGraph } from '../src/c4/graph.mjs';

 const source = 'fixture/Alpha';
@@ -56,9 +57,9 @@
 }

-function catalogAt(f, pin) {
+async function catalogAt(f, pin) {
   const catalog = JSON.parse(f.readDivision('dist/catalog.json'));
   catalog.sources.find(row => row.id === source).commit = pin;
   f.writeDivision('dist/catalog.json', JSON.stringify(catalog));
-  return { ...f, catalogCommit: f.commitDivision('Pin C4 test source') };
+  return { ...f, catalogCommit: await f.publishDivision('Pin C4 test source') };
 }

@@ -85,7 +86,7 @@
 }

-test('preserves design provenance and both routes from the pinned config and graph', () => withPilotFixture(f => {
+test('preserves design provenance and both routes from the pinned config and graph', () => withPilotFixture(async f => {
   const { pin, blobId } = writeDesign(f, litePath);
-  const input = catalogAt(f, pin);
+  const input = await catalogAt(f, pin);
   const later = writeDesign(f, fullPath, text => replace(text, 'payments#B1 Confirm payment', 'payments#B1 Reworded payment'));
   assert.notEqual(later.pin, pin);
@@ -142,5 +143,6 @@
   test('rejects ' + name, () => withPilotFixture(f => {
     const { pin } = writeDesign(f, litePath, text => replace(text, needle, value));
-    assert.throws(() => loadSnapshot(catalogAt(f, pin)), error);
+    const config = JSON.parse(f.readSource(source, 'ontology.config.json'));
+    assert.throws(() => loadSourceGraph({ checkout: f.checkouts.get(source), commit: pin, config }), error);
   }));
 }
```

#### 10.5 `test/c4-graph.test.mjs`

```diff
--- a/test/c4-graph.test.mjs
+++ b/test/c4-graph.test.mjs
@@ -2,9 +2,9 @@
 import assert from 'node:assert/strict';
 import {withPilotFixture} from './fixtures/c4/fixture-repos.mjs';
-import {loadSnapshot} from '../src/c4/snapshot.mjs';
 import {loadSourceGraph,coverageFor} from '../src/c4/graph.mjs';
+const sourceOf=f=>({checkout:f.checkouts.get('fixture/Alpha'),commit:f.sourceCommits.alpha,config:JSON.parse(f.readSource('fixture/Alpha','ontology.config.json'))});
 test('preserves inferred assertion, evidence and coverage', async () => {
  await withPilotFixture(async f => {
-  const s=loadSnapshot(f).sources.get('fixture/Alpha'), g=loadSourceGraph(s);
+  const s=sourceOf(f), g=loadSourceGraph(s);
   const a=[...g.assertions.values()].find(x=>x.relationship.endsWith('#communicates-with'));
   assert.equal(a.basis,'inferred'); assert.ok(g.evidence.has(a.evidenceIris[0]));
@@ -14,5 +14,5 @@
 });
 test('disabled graph is unavailable', async () => {
- await withPilotFixture(async f => { const s=loadSnapshot(f).sources.get('fixture/Alpha'); assert.equal(loadSourceGraph({...s,config:{sourceGraph:{enabled:false}}}).status,'unavailable'); });
+ await withPilotFixture(async f => { const s=sourceOf(f); assert.equal(loadSourceGraph({...s,config:{sourceGraph:{enabled:false}}}).status,'unavailable'); });
 });
 test('highest coverage priority wins and equal conflicts fail', () => {
@@ -23,13 +23,13 @@
 });
 test('stale evidence is rejected at the pinned commit', async () => {
- await withPilotFixture(async f => { f.writeSource('fixture/Alpha','src/app.ts','changed\n'); const commit=f.commitSource('fixture/Alpha','stale'); const s=loadSnapshot(f).sources.get('fixture/Alpha'); assert.throws(()=>loadSourceGraph({...s,commit}),/blob/i); });
+ await withPilotFixture(async f => { f.writeSource('fixture/Alpha','src/app.ts','changed\n'); const commit=f.commitSource('fixture/Alpha','stale'); const s=sourceOf(f); assert.throws(()=>loadSourceGraph({...s,commit}),/blob/i); });
 });
 test('malformed graph is rejected', async () => {
- await withPilotFixture(async f => { f.writeSource('fixture/Alpha','graph/broken.ttl','not turtle'); const commit=f.commitSource('fixture/Alpha','bad'); const s=loadSnapshot(f).sources.get('fixture/Alpha'); assert.throws(()=>loadSourceGraph({...s,commit}),/turtle|parse/i); });
+ await withPilotFixture(async f => { f.writeSource('fixture/Alpha','graph/broken.ttl','not turtle'); const commit=f.commitSource('fixture/Alpha','bad'); const s=sourceOf(f); assert.throws(()=>loadSourceGraph({...s,commit}),/turtle|parse/i); });
 });

 test('Terraform-only deployment role rejects a non-Terraform citation', async () => {
  await withPilotFixture(async f => {
-  const id='fixture/Alpha', s=loadSnapshot(f).sources.get(id);
+  const id='fixture/Alpha', s=sourceOf(f);
   const ttl=f.readSource(id,'graph/manifest.ttl').replace('#implementation>', '#deployment>');
   f.writeSource(id,'graph/manifest.ttl',ttl);
@@ -41,5 +41,5 @@
 test('an enabled optional graph absent at the pinned commit is unavailable',async()=>{
  await withPilotFixture(async f=>{
-  const s=loadSnapshot(f).sources.get('fixture/Alpha');
+  const s=sourceOf(f);
   const g=loadSourceGraph({...s,config:{sourceGraph:{enabled:true,root:'missing-graph',evidence:{}}}});
   assert.equal(g.status,'unavailable');
```

#### 10.6 `test/c4-registry.test.mjs`

```diff
--- a/test/c4-registry.test.mjs
+++ b/test/c4-registry.test.mjs
@@ -32,5 +32,5 @@
   f.writeSource(id,'graph/manifest.ttl',ttl); const sourceCommit=f.commitSource(id,'change kind');
   const catalog=JSON.parse(f.readDivision('dist/catalog.json')); catalog.sources[0].commit=sourceCommit;
-  f.writeDivision('dist/catalog.json',JSON.stringify(catalog)); const catalogCommit=f.commitDivision('new snapshot');
+  f.writeDivision('dist/catalog.json',JSON.stringify(catalog)); const catalogCommit=await f.publishDivision('new snapshot');
   const r=loadRegistries({...f,snapshot:loadSnapshot({...f,catalogCommit})});
   assert.equal(r.mappings.length,0); assert.ok(r.gaps.length);
```

#### 10.7 `test/c4-schema-compatibility.test.mjs`

```diff
--- a/test/c4-schema-compatibility.test.mjs
+++ b/test/c4-schema-compatibility.test.mjs
@@ -103,5 +103,4 @@
   ['missing evidence file', text => text.replace(pathPredicate + ' "src/app.ts"', pathPredicate + ' "src/missing.ts"'), /evidence path missing/i],
   ['invalid line range', text => text.replace('<' + kit + 'endLine> "1"', '<' + kit + 'endLine> "2"'), /evidence line range/i],
-  ['uncovered evidence', text => text.replace('<' + kit + 'pathSelector> "src/**"', '<' + kit + 'pathSelector> "covered/**"'), /evidence path is not covered/i],
 ]) {
   test('rejects ' + name + ' with otherwise valid input', () => withPilotFixture(f => {
```

#### 10.8 `test/c4-snapshot.test.mjs`

```diff
--- a/test/c4-snapshot.test.mjs
+++ b/test/c4-snapshot.test.mjs
@@ -2,4 +2,5 @@
 import assert from 'node:assert/strict';
 import {createHash} from 'node:crypto';
+import {rmSync} from 'node:fs';
 import {withPilotFixture} from './fixtures/c4/fixture-repos.mjs';
 import {loadSnapshot} from '../src/c4/snapshot.mjs';
@@ -14,14 +15,11 @@
   });
 });
-test('missing and wrong source checkouts fail closed', async () => {
+test('B11: a snapshot reads no source checkout, whatever state the checkouts are in', async () => {
   await withPilotFixture(async f => {
-    assert.throws(() => loadSnapshot({...f,checkouts:new Map()}),/checkout/i);
-    const wrong = new Map(f.checkouts); wrong.set('fixture/Alpha',f.checkouts.get('fixture/Beta'));
-    assert.throws(() => loadSnapshot({...f,checkouts:wrong}),/origin|identity/i);
+    const before = loadSnapshot(f);
+    for (const checkout of f.checkouts.values()) rmSync(checkout, {recursive:true});
+    assert.deepEqual(loadSnapshot(f), before);
   });
 });
-test('dirty source checkout fails closed', async () => {
-  await withPilotFixture(async f => { f.writeSource('fixture/Alpha','README.md','modified'); assert.throws(()=>loadSnapshot(f),/dirty/i); });
-});
 test('unavailable source commit fails closed', async () => {
   await withPilotFixture(async f => { assert.throws(()=>readAtCommit(f.checkouts.get('fixture/Alpha'),'0'.repeat(40),'README.md'),/commit/i); });
```

#### 10.9 `test/collected-graph-loader.test.mjs`

```diff
--- a/test/collected-graph-loader.test.mjs
+++ b/test/collected-graph-loader.test.mjs
@@ -10,8 +10,8 @@
   const source = createGraphSource(files);
   try {
-    const { files: parsed, ...loaded } = loadSourceGraph({ checkout: source.dir, commit: source.commit, config: configOf(files), allowUncoveredEvidence: true });
+    const { files: parsed, ...loaded } = loadSourceGraph({ checkout: source.dir, commit: source.commit, config: configOf(files) });
     assert.deepEqual(parsed.map((file) => file.file), ['graph/graph.ttl']);
     const known = new Map(Object.entries(files).map(([path, text]) => [path, { blobId: blobId(text), lineCount: kitLineCount(text) }]));
-    const again = interpretSourceGraph({ quads: parsed.flatMap((file) => file.quads), evidenceSelectors: configOf(files).sourceGraph.evidence, fileAt: (path) => known.get(path), allowUncoveredEvidence: true });
+    const again = interpretSourceGraph({ quads: parsed.flatMap((file) => file.quads), evidenceSelectors: configOf(files).sourceGraph.evidence, fileAt: (path) => known.get(path) });
     assert.deepEqual(again, loaded);
   } finally { source.cleanup(); }
@@ -30,12 +30,10 @@
 });

-test('conflicting coverage makes the graph invalid, whether or not uncovered evidence is allowed', () => {
+test('conflicting coverage makes the graph invalid', () => {
   const files = usageGraphFiles();
   files['graph/graph.ttl'] += ':clash a kit:GraphCoverage ; kit:pathSelector "src/**" ; kit:priority 0 ; kit:status kit:unknown ; kit:reason "clash" .\n';
   const source = createGraphSource(files);
   try {
-    for (const allowUncoveredEvidence of [true, false]) {
-      assert.throws(() => loadSourceGraph({ checkout: source.dir, commit: source.commit, config: configOf(files), allowUncoveredEvidence }), /conflicting coverage priority/);
-    }
+    assert.throws(() => loadSourceGraph({ checkout: source.dir, commit: source.commit, config: configOf(files) }), /conflicting coverage priority/);
   } finally { source.cleanup(); }
 });
```

#### 10.10 `test/fixtures/c4/fixture-repos.mjs`

```diff
--- a/test/fixtures/c4/fixture-repos.mjs
+++ b/test/fixtures/c4/fixture-repos.mjs
@@ -48,5 +48,5 @@
     await publishCollected(divisionRoot,new Map(sources));
     const catalogCommit=commit(divisionRoot,'catalog');
-    await run({divisionRoot,catalogCommit,registryCommit:catalogCommit,checkouts:new Map(sources),sourceCommits,keys,codeSupplement:()=>({sourceId:'fixture/Alpha',path:'src/app.ts',startLine:1,endLine:1,blobId:git(alpha,'hash-object','src/app.ts'),component:keys.alphaComponent,reason:'Inspected code',role:'implementation'}),outputDir:join(root,'output'),writeDivision:(p,d)=>put(divisionRoot,p,d),readDivision:p=>readFileSync(join(divisionRoot,p),'utf8'),commitDivision:m=>commit(divisionRoot,m),readSource:(id,p)=>readFileSync(join(new Map(sources).get(id),p),'utf8'),writeSource:(id,p,d)=>put(new Map(sources).get(id),p,d),commitSource:(id,m)=>commit(new Map(sources).get(id),m)});
+    await run({divisionRoot,catalogCommit,registryCommit:catalogCommit,checkouts:new Map(sources),sourceCommits,keys,codeSupplement:()=>({sourceId:'fixture/Alpha',path:'src/app.ts',startLine:1,endLine:1,blobId:git(alpha,'hash-object','src/app.ts'),component:keys.alphaComponent,reason:'Inspected code',role:'implementation'}),outputDir:join(root,'output'),writeDivision:(p,d)=>put(divisionRoot,p,d),readDivision:p=>readFileSync(join(divisionRoot,p),'utf8'),commitDivision:m=>commit(divisionRoot,m),publishDivision:async m=>{await publishCollected(divisionRoot,new Map(sources));return commit(divisionRoot,m);},readSource:(id,p)=>readFileSync(join(new Map(sources).get(id),p),'utf8'),writeSource:(id,p,d)=>put(new Map(sources).get(id),p,d),commitSource:(id,m)=>commit(new Map(sources).get(id),m)});
   } finally { rmSync(root,{recursive:true,force:true}); }
 }
```

#### 10.11 `test/impact-corpus/export-bundles.mjs`

```diff
--- a/test/impact-corpus/export-bundles.mjs
+++ b/test/impact-corpus/export-bundles.mjs
@@ -6,4 +6,5 @@
 import { buildImpactBundle } from '../../src/c4/impact-bundle.mjs';
 import { readAtCommit } from '../../src/c4/git.mjs';
+import { readInspectedFiles } from '../../src/c4/inspected.mjs';
 import { loadSnapshot } from '../../src/c4/snapshot.mjs';
 import { loadRegistries } from '../../src/c4/registry.mjs';
@@ -24,8 +25,8 @@
     }
   }
-  const snapshot = loadSnapshot({ divisionRoot: options.cwd, catalogCommit, checkouts });
+  const snapshot = loadSnapshot({ divisionRoot: options.cwd, catalogCommit });
   const registry = loadRegistries({ divisionRoot: options.cwd, registryCommit, snapshot });
   const masterList = loadMasterList({ divisionRoot: options.cwd, catalogCommit });
-  return { snapshot, registry, masterList };
+  return { snapshot, registry, masterList, checkouts };
 }

@@ -59,6 +60,6 @@
         if (step.exit !== 0) return;
         try {
-          const { snapshot, registry, masterList } = loadFromRealArgs(argv, options);
-          const extraFiles = collectExtraFiles(argv);
+          const { snapshot, registry, masterList, checkouts } = loadFromRealArgs(argv, options);
+          const extraFiles = readInspectedFiles({ snapshot, checkouts, wanted: collectExtraFiles(argv) });
           const catalogCommit = argv[argv.indexOf('--catalog-commit') + 1];
           const catalogBytes = readAtCommit(options.cwd, catalogCommit, 'dist/catalog.json');
```

#### 10.12 `test/impact-input.test.mjs`

```diff
--- a/test/impact-input.test.mjs
+++ b/test/impact-input.test.mjs
@@ -11,4 +11,5 @@
 import { buildImpactBundle, writeImpactBundle } from '../src/c4/impact-bundle.mjs';
 import { readAtCommit } from '../src/c4/git.mjs';
+import { readInspectedFiles } from '../src/c4/inspected.mjs';

 const load = f => { const snapshot = loadSnapshot(f); return { snapshot, registry: loadRegistries({ divisionRoot: f.divisionRoot, registryCommit: f.registryCommit, snapshot }) }; };
@@ -28,10 +29,10 @@
 }));

-test('unavailable graphs carry their reason and no schema version', () => withPilotFixture(f => {
+test('unavailable graphs carry their reason and no schema version', () => withPilotFixture(async f => {
   f.writeSource('fixture/Alpha', 'ontology.config.json', JSON.stringify({ sourceGraph: { enabled: false } }));
   const pin = f.commitSource('fixture/Alpha', 'disable');
   const catalog = JSON.parse(f.readDivision('dist/catalog.json')); catalog.sources[0].commit = pin;
   f.writeDivision('dist/catalog.json', JSON.stringify(catalog));
-  const catalogCommit = f.commitDivision('pin');
+  const catalogCommit = await f.publishDivision('pin');
   const snapshot = loadSnapshot({ ...f, catalogCommit });
   const alpha = buildImpactInput({ snapshot, registry: null }).sources[0];
@@ -44,5 +45,6 @@
     const bundle = buildImpactBundle({ snapshot, registry,
       catalogBytes: Buffer.from(readAtCommit(f.divisionRoot, f.catalogCommit, 'dist/catalog.json')),
-      extraFiles: [{ sourceId: 'fixture/Alpha', path: 'src/App.cs' }, { sourceId: 'fixture/Alpha', path: 'missing.txt' }] });
+      extraFiles: readInspectedFiles({ snapshot, checkouts: f.checkouts,
+        wanted: [{ sourceId: 'fixture/Alpha', path: 'src/App.cs' }, { sourceId: 'fixture/Alpha', path: 'missing.txt' }] }) });
     writeImpactBundle(bundle, join(dir, 'b'));
     const manifest = JSON.parse(readFileSync(join(dir, 'b', 'manifests', bundle.id + '.json')));
```

#### 10.13 `test/impact-relationship-names.test.mjs`

```diff
--- a/test/impact-relationship-names.test.mjs
+++ b/test/impact-relationship-names.test.mjs
@@ -9,5 +9,5 @@
 const keysOf = (input, id) => Object.keys(input.sources.find((s) => s.id === id));

-function withDeclarations(f, { registered, granted }) {
+async function withDeclarations(f, { registered, granted }) {
   f.writeDivision('division.json', JSON.stringify({ namespace: DIV, stewards: ['steward-one'] }));
   const manifest = JSON.parse(f.readDivision('sources.json'));
@@ -24,5 +24,5 @@
     f.writeDivision('dist/catalog.json', JSON.stringify(catalog));
   }
-  return f.commitDivision('declarations');
+  return f.publishDivision('declarations');
 }

@@ -35,6 +35,6 @@
 }));

-test('a registered and a granted declaration reach the impact input in order (B6)', () => withPilotFixture((f) => {
-  const catalogCommit = withDeclarations(f, {
+test('a registered and a granted declaration reach the impact input in order (B6)', () => withPilotFixture(async (f) => {
+  const catalogCommit = await withDeclarations(f, {
     registered: [{ division: DIV, namespace: ALPHA_NS }],
     granted: JSON.stringify({ schemaVersion: 1, relationshipNames: [{ division: DIV, namespace: 'https://beta.example/#' }] }) });
@@ -45,6 +45,6 @@
 }));

-test('an invalid granted file marks the source, and another division is ignored', () => withPilotFixture((f) => {
-  const catalogCommit = withDeclarations(f, { registered: [{ division: 'https://other.test/#', namespace: ALPHA_NS }], granted: '{ not json' });
+test('an invalid granted file marks the source, and another division is ignored', () => withPilotFixture(async (f) => {
+  const catalogCommit = await withDeclarations(f, { registered: [{ division: 'https://other.test/#', namespace: ALPHA_NS }], granted: '{ not json' });
   const input = buildImpactInput({ snapshot: loadSnapshot({ ...f, catalogCommit }), registry: null });
   assert.equal(input.sources.find((s) => s.id === 'fixture/Beta').relationshipDeclaration, 'invalid');
@@ -53,6 +53,6 @@
 }));

-test('an invalid registered declaration that reached main is marked, not fatal', () => withPilotFixture((f) => {
-  const catalogCommit = withDeclarations(f, { registered: [{ division: DIV, namespace: DIV }] });
+test('an invalid registered declaration that reached main is marked, not fatal', () => withPilotFixture(async (f) => {
+  const catalogCommit = await withDeclarations(f, { registered: [{ division: DIV, namespace: DIV }] });
   const input = buildImpactInput({ snapshot: loadSnapshot({ ...f, catalogCommit }), registry: null });
   assert.equal(input.sources.find((s) => s.id === 'fixture/Alpha').relationshipDeclaration, 'invalid');
```

#### 10.14 `test/large-graph-fixture.test.mjs`

```diff
--- a/test/large-graph-fixture.test.mjs
+++ b/test/large-graph-fixture.test.mjs
@@ -17,19 +17,19 @@
   const manifest = await readFile(join(root, 'bundle', 'manifests', id + '.json'), 'utf8');
   const files = JSON.parse(manifest).files;
-  const turtle = files.find(f => f.role === 'graphTurtle');
+  const graph = files.find(f => f.role === 'impactInput');
   const projection = files.find(f => f.role === 'projection');
-  assert.ok(turtle && projection);
+  assert.ok(graph && projection);
   return {
     id, manifest,
-    turtle: await readFile(join(root, 'bundle', 'blobs', turtle.sha256), 'utf8'),
+    graph: await readFile(join(root, 'bundle', 'blobs', graph.sha256), 'utf8'),
     projection: JSON.parse(await readFile(join(root, 'bundle', 'blobs', projection.sha256), 'utf8'))
   };
 }

-test('two independent checkouts produce identical landscape manifests and Turtle', async t => {
+test('two independent checkouts produce identical landscape manifests and graphs', async t => {
   const first = await generate(t);
   const second = await generate(t);
-  assert.deepEqual({ id: first.id, manifest: first.manifest, turtle: first.turtle },
-    { id: second.id, manifest: second.manifest, turtle: second.turtle });
+  assert.deepEqual({ id: first.id, manifest: first.manifest, graph: first.graph },
+    { id: second.id, manifest: second.manifest, graph: second.graph });
 });

@@ -37,5 +37,5 @@
   const a = await generate(t, '17');
   const b = await generate(t, '18');
-  assert.notEqual(a.turtle, b.turtle);
+  assert.notEqual(a.graph, b.graph);
   assert.notEqual(a.id, b.id);
 });
```

#### 10.15 `test/representative-fixture.test.mjs`

```diff
--- a/test/representative-fixture.test.mjs
+++ b/test/representative-fixture.test.mjs
@@ -20,5 +20,5 @@
     assert.equal(catalog.sources.length, 3);
     assert.ok(catalog.concepts.length >= 20);
-    const snapshot = loadSnapshot({ divisionRoot: f.divisionRoot, catalogCommit: f.commit, checkouts: f.checkouts });
+    const snapshot = loadSnapshot({ divisionRoot: f.divisionRoot, catalogCommit: f.commit });
     const registry = loadRegistries({ divisionRoot: f.divisionRoot, registryCommit: f.commit, snapshot });
     assert.equal(registry.bindings.length, 2);
@@ -58,5 +58,5 @@
     assert.ok(catalog.relations.length >= 40);

-    const snapshot = loadSnapshot({ divisionRoot: f.divisionRoot, catalogCommit: f.commit, checkouts: f.checkouts });
+    const snapshot = loadSnapshot({ divisionRoot: f.divisionRoot, catalogCommit: f.commit });
     for (const source of snapshot.sources.values()) {
       assert.equal(source.graphState.status, 'available');
```

#### 10.16 `test/usage-coverage.test.mjs`

```diff
--- a/test/usage-coverage.test.mjs
+++ b/test/usage-coverage.test.mjs
@@ -13,13 +13,7 @@
 }

-test('C4 views and impact are unchanged: by default the loader still refuses evidence outside covered areas', () => {
+test('ADR 0067: the loader keeps uncovered evidence and still verifies it', () => {
   withSource(files(), (source) => {
-    assert.throws(() => loadSourceGraph({ checkout: source.dir, commit: source.commit, config: config(files()) }), /evidence path is not covered/);
-  });
-});
-
-test('ADR 0064: with allowUncoveredEvidence the loader keeps uncovered evidence and still verifies it', () => {
-  withSource(files(), (source) => {
-    const graph = loadSourceGraph({ checkout: source.dir, commit: source.commit, config: config(files()), allowUncoveredEvidence: true });
+    const graph = loadSourceGraph({ checkout: source.dir, commit: source.commit, config: config(files()) });
     assert.equal(graph.status, 'available');
     assert.equal(graph.evidence.get(G + 'e-vendor').path, 'vendor/lib.ts');
@@ -27,5 +21,5 @@
   const tampered = { ...files(), 'vendor/lib.ts': 'changed after the graph was written\n' };
   withSource(tampered, (source) => {
-    assert.throws(() => loadSourceGraph({ checkout: source.dir, commit: source.commit, config: config(tampered), allowUncoveredEvidence: true }), /evidence blob mismatch/);
+    assert.throws(() => loadSourceGraph({ checkout: source.dir, commit: source.commit, config: config(tampered) }), /evidence blob mismatch/);
   });
 });
```

#### 10.17 `test/workspace-bundle.test.mjs`

```diff
--- a/test/workspace-bundle.test.mjs
+++ b/test/workspace-bundle.test.mjs
@@ -21,6 +21,6 @@
     const fixture = await setup(root);
     const args = { divisionRoot: fixture.divisionRoot, catalogCommit: fixture.commit,
-      registryCommit: fixture.commit, checkouts: fixture.checkouts };
-    await run(args, parent);
+      registryCommit: fixture.commit };
+    await run(args, parent, fixture.checkouts);
   } finally {
     try { teardown(root); } catch (error) { if (error.code !== 'ENOENT') throw error; }
@@ -35,6 +35,6 @@
 }

-async function republish(args) {
-  const flags = [...args.checkouts].flatMap(([id, path]) => ['--checkout', `${id}=${path}`]);
+async function republish(args, checkouts) {
+  const flags = [...checkouts].flatMap(([id, path]) => ['--checkout', `${id}=${path}`]);
   await runCli(['build', ...flags], { root: args.divisionRoot });
   return { ...args, catalogCommit: commit(args.divisionRoot, 'Publish fixture catalog') };
@@ -59,29 +59,21 @@
   assert.ok(bindings.every(edge => edge.from.sourceId !== edge.to.sourceId));
   assert.ok(bundle.manifest.files.some(file => file.role === 'graphEvidence'));
-  assert.deepEqual(buildBundle({ ...args, checkouts: new Map([...args.checkouts].reverse()) }).manifestBytes,
-    bundle.manifestBytes);
+  assert.deepEqual(buildBundle(args).manifestBytes, bundle.manifestBytes);
 }));

-test('rejects an absent checkout and a checkout from the wrong repository', () => withFixture(args => {
-  assert.throws(() => buildBundle({ ...args, checkouts: new Map() }), /checkout/i);
-  const wrong = new Map(args.checkouts);
-  wrong.set('fixture/ecommerce', wrong.get('fixture/warehouse'));
-  assert.throws(() => buildBundle({ ...args, checkouts: wrong }), /origin identity/i);
-}));
-
-test('rejects an evidence blob changed by a later source commit', () => withFixture(async args => {
-  const checkout = args.checkouts.get('fixture/ecommerce');
+test('evidence changed by a later source commit is a gap, and the earlier commit still builds', () => withFixture(async (args, parent, checkouts) => {
+  const checkout = checkouts.get('fixture/ecommerce');
   await appendFile(join(checkout, 'docs/architecture.md'), 'New line without updating graph evidence.\n');
   commit(checkout, 'Stale evidence');
-  const changed = await republish(args);
-  assert.throws(() => buildBundle(changed), /evidence blob mismatch/);
+  const changed = published(buildBundle(await republish(args, checkouts)));
+  assert.ok(changed.gaps.some(gap => gap.code === 'graph-unavailable' && gap.sourceId === 'fixture/ecommerce' && gap.reason === 'Source graph is invalid: evidence blob mismatch'));
   assert.equal(buildBundle(args).manifest.divisionCommit, args.catalogCommit);
 }));

-test('publishes a gap for an optional source graph and excludes stale bindings', () => withFixture(async args => {
-  const checkout = args.checkouts.get('fixture/warehouse');
+test('publishes a gap for an optional source graph and excludes stale bindings', () => withFixture(async (args, parent, checkouts) => {
+  const checkout = checkouts.get('fixture/warehouse');
   await rm(join(checkout, 'ontology.config.json'));
   commit(checkout, 'Disable the optional graph');
-  const bundle = buildBundle(await republish(args));
+  const bundle = buildBundle(await republish(args, checkouts));
   const projection = published(bundle);
   assert.equal(bundle.manifest.sources.find(source => source.id === 'fixture/warehouse').graphStatus, 'unavailable');
@@ -138,6 +130,6 @@
   }));

-test('bundles mixed graph versions under the existing envelope', () => withFixture(async args => {
-  const checkout = args.checkouts.get('fixture/ecommerce');
+test('bundles mixed graph versions under the existing envelope', () => withFixture(async (args, parent, checkouts) => {
+  const checkout = checkouts.get('fixture/ecommerce');
   const graphFile = join(checkout, 'graph/manifest.ttl');
   const turtle = await readFile(graphFile, 'utf8');
@@ -148,9 +140,9 @@
     .replace(legacyRole, '#role-implementation>'));
   const upgradedSource = commit(checkout, 'Publish version 2 fixture graph');
-  const absentCheckout = args.checkouts.get('fixture/warehouse');
+  const absentCheckout = checkouts.get('fixture/warehouse');
   await rm(join(absentCheckout, 'ontology.config.json'));
   commit(absentCheckout, 'Disable optional fixture graph');

-  const bundle = buildBundle(await republish(args));
+  const bundle = buildBundle(await republish(args, checkouts));
   assert.equal(bundle.manifest.schemaVersion, 1);
   const sources = new Map(bundle.manifest.sources.map(source => [source.id, source]));
@@ -160,5 +152,4 @@
   assert.equal(sources.get('fixture/warehouse').graphStatus, 'unavailable');
   assert.equal(sources.get('fixture/warehouse').graphSchemaVersion, null);
-  assert.ok(bundle.manifest.files.some(file => file.sourceId === 'fixture/ecommerce' && file.role === 'graphTurtle'));
   assert.ok(published(bundle).entities.some(entity => entity.key.sourceId === 'fixture/ecommerce' && entity.key.kind === 'node'));
   assert.ok(published(bundle).edges.some(edge => edge.provenance.evidence.some(evidence => evidence.role === 'implementation')));
```

#### 10.18 `src/c4/cli.mjs`

```diff
--- a/src/c4/cli.mjs
+++ b/src/c4/cli.mjs
@@ -5,4 +5,5 @@
 import {pathToFileURL} from 'node:url';
 import {loadSnapshot} from './snapshot.mjs';
+import {readInspectedFiles} from './inspected.mjs';
 import {loadRegistries} from './registry.mjs';
 import {loadMasterList} from './master-list.mjs';
@@ -28,5 +29,5 @@
   const output=canonicalPath(resolve(cwd,v.output));
   for(const root of [resolve(cwd),...checkouts.values()]) {const rel=relative(canonicalPath(root),output);if(!rel || (!rel.startsWith('..')&&!isAbsolute(rel))) throw new Error('output must be outside repositories');}
-  const snapshot=loadSnapshot({divisionRoot:cwd,catalogCommit:v['catalog-commit'],checkouts});
+  const snapshot=loadSnapshot({divisionRoot:cwd,catalogCommit:v['catalog-commit']});
   const registry=loadRegistries({divisionRoot:cwd,registryCommit:v['registry-commit'],snapshot});
   const masterList=loadMasterList({divisionRoot:cwd,catalogCommit:v['catalog-commit']});
@@ -63,5 +64,5 @@
   // Build and write impact bundle
   const catalogBytes=pinnedBytes(cwd,v['catalog-commit'],'dist/catalog.json');
-  const bundle=buildImpactBundle({snapshot,registry,masterList,catalogBytes,extraFiles});
+  const bundle=buildImpactBundle({snapshot,registry,masterList,catalogBytes,extraFiles:readInspectedFiles({snapshot,checkouts,wanted:extraFiles})});
   writeImpactBundle(bundle,join(staging,'bundle'));

```

#### 10.19 `src/c4/extract.mjs` (new)

```js
/**
 * A cited file as snapshots carry it (feature #478, ADR 0067): the source file's line count, with the original text on
 * every collected line and nothing on the others. It is not the source file, so its blob id does not match.
 */
export function citedExtract(source, path) {
  const file = source.cited.files.get(path);
  if (!file) throw new Error(`${source.id}: no lines of ${path} were collected`);
  const lines = new Array(file.lineCount).fill('');
  const place = (startLine, text) => text.split('\n').forEach((line, index) => { lines[startLine - 1 + index] = line; });
  if (file.pageHeader !== null) place(1, file.pageHeader);
  for (const { iri, path: cited, startLine } of source.graphState.evidence.values()) {
    if (cited === path) place(startLine, source.cited.evidence.get(iri).citedText);
  }
  for (const binding of source.cited.bindings) if (binding.path === path) place(binding.startLine, binding.citedText);
  return Buffer.from(`${lines.join('\n')}\n`, 'utf8');
}
```

#### 10.20 `src/c4/graph.mjs`

```diff
--- a/src/c4/graph.mjs
+++ b/src/c4/graph.mjs
@@ -36,5 +36,5 @@
 }
 /** Loads a source's graph from an open checkout and verifies every citation against the whole file. */
-export function loadSourceGraph({checkout,commit,config,allowUncoveredEvidence=false,read=pinnedReader(checkout,commit)}) {
+export function loadSourceGraph({checkout,commit,config,read=pinnedReader(checkout,commit)}) {
   const cfg=config?.sourceGraph;
   if(!cfg?.enabled) return unavailable('Source graph not enabled');
@@ -45,5 +45,5 @@
   // Read outside the parse guard, so a git failure is never reported as invalid Turtle (feature #441, ADR 0062).
   const files=names.map(file=>{const text=readAtCommit(checkout,commit,file); try {return {file,quads:new Parser().parse(text)};} catch(e) {throw new Error(`invalid Turtle in ${file}: ${e.message}`);} });
-  return {...interpretSourceGraph({quads:files.flatMap(f=>f.quads),evidenceSelectors:cfg.evidence,fileAt:read,allowUncoveredEvidence}),files};
+  return {...interpretSourceGraph({quads:files.flatMap(f=>f.quads),evidenceSelectors:cfg.evidence,fileAt:read}),files};
 }
 /**
@@ -51,5 +51,5 @@
  * lineCount: from the whole file when the graph is collected, and from dist/graphs.nq when a snapshot is built.
  */
-export function interpretSourceGraph({quads,evidenceSelectors,fileAt,allowUncoveredEvidence=false}) {
+export function interpretSourceGraph({quads,evidenceSelectors,fileAt}) {
   const store=new Store(quads);
   const objects=(subject,predicate)=>store.getObjects(n(subject),n(predicate),null);
@@ -92,6 +92,6 @@
     if(!Number.isSafeInteger(startLine)||!Number.isSafeInteger(endLine)||startLine<1||endLine<startLine||endLine>file.lineCount) throw new Error('invalid evidence line range');
     if(!Array.isArray(evidenceSelectors?.[role]) || !evidenceSelectors[role].some(selector=>matches(selector,path))) throw new Error(`evidence role selector mismatch on ${iri}: ${roleIri}`);
-    // Collection keeps and marks uncovered evidence (feature #478); C4 views and impact refuse it (ADR 0064).
-    if(coverageFor(graph,path).status!=='covered' && !allowUncoveredEvidence) throw new Error('evidence path is not covered');
+    // Evidence outside covered areas is kept, and reported as a gap (feature #478); conflicting coverage is refused.
+    coverageFor(graph,path);
     evidence.set(iri,{iri,path,startLine,endLine,blobId,role});
     lineCounts.set(path,file.lineCount);
@@ -134,4 +134,14 @@
   return graph;
 }
+// One gap for each cited range outside covered areas. The workspace shows only a gap's code and reason, so the reason names the file, lines and area.
+function uncoveredEvidence(sourceId,graph) {
+ const gaps=new Map();
+ for(const {path,startLine,endLine} of graph.evidence.values()) {
+  const {status,reason,coverageIri}=coverageFor(graph,path);
+  if(status==='covered') continue;
+  gaps.set(JSON.stringify([path,startLine,endLine]),{code:'evidence-uncovered',sourceId,...(coverageIri?{coverageIri}:{}),reason:`${path} lines ${startLine}-${endLine} are cited from an area marked ${status}: ${reason}`});
+ }
+ return [...gaps.values()];
+}
 export function coverageGaps(snapshot) {
  const gaps=[];
@@ -140,4 +150,5 @@
   if(graph?.status!=='available') {gaps.push({code:'graph-unavailable',sourceId:source.id,reason:graph?.reason??'Graph unavailable'});continue;}
   for(const c of graph.coverage ?? []) if(c.status!=='covered') gaps.push({code:'coverage-'+c.status,sourceId:source.id,coverageIri:c.iri,selector:c.selector,reason:c.reason});
+  gaps.push(...uncoveredEvidence(source.id,graph));
  }
  return gaps.sort((a,b)=>JSON.stringify(a)<JSON.stringify(b)?-1:JSON.stringify(a)>JSON.stringify(b)?1:0);
```

#### 10.21 `src/c4/impact-bundle.mjs`

```diff
--- a/src/c4/impact-bundle.mjs
+++ b/src/c4/impact-bundle.mjs
@@ -2,7 +2,7 @@
 import { mkdirSync, mkdtempSync, renameSync, rmSync, writeFileSync, lstatSync } from 'node:fs';
 import { basename, dirname, join, resolve } from 'node:path';
-import { hash, jsonBytes, pinnedBytes } from '../workspace/bundle.mjs';
+import { hash, jsonBytes } from '../workspace/bundle.mjs';
 import { buildImpactInput, impactInputBytes } from './impact-input.mjs';
-import { listAtCommit, readAtCommit } from './git.mjs';
+import { citedExtract } from './extract.mjs';
 import { MASTER_LIST_PATH } from './master-list.mjs';

@@ -27,10 +27,6 @@
   // evidence files from each source
   for (const source of snapshot.sources.values()) {
-    const { id, commit, checkout, config, graphState: g } = source;
-    if (g.status !== 'available') continue;
-    for (const evidence of g.evidence.values()) {
-      // Evidence records often share a file; its pinned bytes are the same, so read it once.
-      if (files.has(JSON.stringify(['graphEvidence', id, evidence.path]))) continue;
-      include('graphEvidence', id, evidence.path, pinnedBytes(checkout, commit, evidence.path));
+    for (const path of new Set([...source.graphState.evidence.values()].map(evidence => evidence.path))) {
+      include('graphEvidence', source.id, path, citedExtract(source, path));
     }
   }
@@ -41,19 +37,11 @@
       const source = snapshot.sources.get(binding.identityEvidence.sourceId);
       if (source) {
-        include('graphEvidence', source.id, binding.identityEvidence.path,
-          pinnedBytes(source.checkout, source.commit, binding.identityEvidence.path));
+        include('graphEvidence', source.id, binding.identityEvidence.path, citedExtract(source, binding.identityEvidence.path));
       }
     }
   }

-  // extra files (inspectedSource)
-  for (const { sourceId, path } of extraFiles) {
-    const source = snapshot.sources.get(sourceId);
-    if (!source) continue;
-    const content = readAtCommit(source.checkout, source.commit, path);
-    if (content !== null) {
-      include('inspectedSource', sourceId, path, Buffer.from(content, 'utf8'));
-    }
-  }
+  // whole files an architect inspected in a source checkout
+  for (const { sourceId, path, bytes } of extraFiles) include('inspectedSource', sourceId, path, bytes);

   // manifest
```

#### 10.22 `src/c4/inspected.mjs` (new)

```js
import {readAtCommit,verifyCheckout} from './git.mjs';
/**
 * Reads the whole files an architect inspected. The engine checks each one's blob id, so its source's checkout is
 * needed; nothing else a command does needs one (feature #478, ADR 0067).
 */
export function readInspectedFiles({snapshot,checkouts,wanted}) {
  const found=[];
  for (const {sourceId,path} of wanted) {
    const source=snapshot.sources.get(sourceId);
    if (!source) continue;
    const checkout=checkouts.get(sourceId);
    if (!checkout) throw new Error(`inspecting ${path} needs --checkout ${sourceId}=/absolute/path`);
    verifyCheckout(checkout,source.url,source.commit);
    const text=readAtCommit(checkout,source.commit,path);
    if (text!==null) found.push({sourceId,path,bytes:Buffer.from(text,'utf8')});
  }
  return found;
}
```

#### 10.23 `src/c4/registry.mjs`

```diff
--- a/src/c4/registry.mjs
+++ b/src/c4/registry.mjs
@@ -9,8 +9,6 @@
   const source=snapshot.sources.get(e.sourceId);
   if(!source || !nonempty(e.reason) || !Number.isSafeInteger(e.startLine) || !Number.isSafeInteger(e.endLine) || e.startLine<1 || e.endLine<e.startLine || !/^[a-f0-9]{40}$/.test(e.blobId)) return false;
-  let content; try {content=readAtCommit(source.checkout,source.commit,e.path);} catch {return false;}
-  if(content===null) return false;
-  const bytes=Buffer.from(content), blob=createHash('sha1').update(`blob ${bytes.length}\0`).update(bytes).digest('hex');
-  return blob===e.blobId && e.endLine<=(content.endsWith('\n')?content.split('\n').length-1:content.split('\n').length);
+  // The build verified these lines against the whole file when it collected them (ADR 0066).
+  return source.cited.bindings.some(b=>b.path===e.path && b.startLine===e.startLine && b.endLine===e.endLine && b.blobId===e.blobId);
 }
 function support(snapshot,sourceId,nodeIri,assertionIri,evidenceIri) {
```

#### 10.24 `src/c4/snapshot.mjs`

```diff
--- a/src/c4/snapshot.mjs
+++ b/src/c4/snapshot.mjs
@@ -1,6 +1,7 @@
 import {createHash} from 'node:crypto';
-import {readAtCommit,verifyCheckout} from './git.mjs';
-import {loadSourceGraph} from './graph.mjs';
-import {DECLARATION_PATH,declaredNamespace,parseDeclarationFile,validateDeclarations} from '../relationships.mjs';
+import {readAtCommit} from './git.mjs';
+import {interpretSourceGraph} from './graph.mjs';
+import {GRAPHS_FILE,collectedStatements,parseGraphs,readCited} from '../collected-graph-format.mjs';
+import {declaredNamespace,parseDeclarationFile,validateDeclarations} from '../relationships.mjs';
 // Registered sources must match sources.json exactly; granted sources have no manifest entry (ADR 0012),
 // so their clone URL is derived from the repository id.
@@ -17,5 +18,5 @@
 }
 // B6, ADR 0056: a source's relationship name declaration for this division, {namespace}, {invalid:true} or null.
-function relationshipNamesFor({source,configEntry,checkout,catalog,divisionNamespace}) {
+function relationshipNamesFor({source,configEntry,declaration,catalog,divisionNamespace}) {
   if (!divisionNamespace) return null;
   const options={coreNamespace:divisionNamespace,otherNamespaces:catalog.sources.filter(s=>s.id!==source.id).map(s=>s.namespace).filter(Boolean)};
@@ -25,7 +26,6 @@
     result=validateDeclarations(configEntry.relationshipNames,{...options,file:`sources.json (${source.id})`});
   } else {
-    const text=readAtCommit(checkout,source.commit,DECLARATION_PATH);
-    if (text===null) return null;
-    result=parseDeclarationFile(text,options);
+    if (declaration===null) return null;
+    result=parseDeclarationFile(declaration,options);
   }
   if (result.problems.length) return {invalid:true};
@@ -33,5 +33,15 @@
   return namespace ? {namespace} : null;
 }
-export function loadSnapshot({divisionRoot,catalogCommit,checkouts}) {
+const UNAVAILABLE={'graph-not-enabled':'Source graph not enabled','graph-absent':'Source graph absent at pinned commit','graph-not-collected':'Source graph was not collected before the source became unreadable'};
+function graphStateFor(source,statements,cited) {
+  if (source.graph.status!=='available') {
+    const {code,detail}=source.graph.reason;
+    return {status:'unavailable',reason:UNAVAILABLE[code]??`Source graph is invalid: ${detail}`,nodes:new Map(),assertions:new Map(),evidence:new Map(),coverage:[]};
+  }
+  try { return interpretSourceGraph({quads:statements,evidenceSelectors:cited.evidenceSelectors,fileAt:path=>cited.files.get(path)}); }
+  catch (error) { throw new Error(`${source.id}: collected graph in dist/graphs.nq is not valid: ${error.message}`,{cause:error}); }
+}
+/** Builds the snapshot of one division commit from the division repository alone (feature #478, ADR 0067). */
+export function loadSnapshot({divisionRoot,catalogCommit}) {
   const raw=readAtCommit(divisionRoot,catalogCommit,'dist/catalog.json');
   const manifestRaw=readAtCommit(divisionRoot,catalogCommit,'sources.json');
@@ -40,14 +50,16 @@
   if (!Array.isArray(catalog.sources) || !Array.isArray(manifest.sources)) throw new Error('invalid source inventory');
   const configMap=sourceInventory(catalog,manifest);
+  const graphsRaw=readAtCommit(divisionRoot,catalogCommit,`dist/${GRAPHS_FILE}`);
+  if (graphsRaw===null || catalog.sources.some(source=>!source.graph)) throw new Error(`division commit ${catalogCommit} was published before source graphs were collected; run the catalog sync, then use the commit it produces`);
+  const graphs=parseGraphs(graphsRaw);
   const divisionNamespace=divisionNamespaceAt(divisionRoot,catalogCommit);
   const entries=[...catalog.sources].sort((a,b)=>a.id < b.id ? -1 : a.id > b.id ? 1 : 0);
   const sources=new Map();
   for (const source of entries) {
-    const configEntry=configMap.get(source.id), checkout=checkouts?.get(source.id);
-    verifyCheckout(checkout,configEntry.url,source.commit);
-    const configRaw=readAtCommit(checkout,source.commit,'ontology.config.json');
-    const config=configRaw ? JSON.parse(configRaw) : {};
-    const relationshipNames=relationshipNamesFor({source,configEntry,checkout,catalog,divisionNamespace});
-    sources.set(source.id,{id:source.id,commit:source.commit,checkout,config,relationshipNames,graphState:loadSourceGraph({checkout,commit:source.commit,config})});
+    const configEntry=configMap.get(source.id), collected=collectedStatements(graphs,source.id,source.commit);
+    if (source.graph.status==='available' && !collected) throw new Error(`${source.id}: collected graph is missing from dist/${GRAPHS_FILE}`);
+    const cited=readCited(collected?.cited??[]);
+    const relationshipNames=relationshipNamesFor({source,configEntry,declaration:cited.relationshipNames,catalog,divisionNamespace});
+    sources.set(source.id,{id:source.id,commit:source.commit,url:configEntry.url,config:cited.evidenceSelectors?{sourceGraph:{evidence:cited.evidenceSelectors}}:{},relationshipNames,cited,graphState:graphStateFor(source,collected?.statements??[],cited)});
   }
   return {id:{catalogCommit,catalogSha256:createHash('sha256').update(raw).digest('hex'),sources:entries.map(({id,commit})=>({id,commit}))},catalog,sources};
```

#### 10.25 `src/collected-graphs.mjs`

```diff
--- a/src/collected-graphs.mjs
+++ b/src/collected-graphs.mjs
@@ -73,5 +73,5 @@
     let config;
     try { config = raw === null ? {} : JSON.parse(raw); } catch (error) { throw new Error(`ontology.config.json: ${error.message}`); }
-    const graph = loadSourceGraph({ checkout, commit, config, read, allowUncoveredEvidence: true });
+    const graph = loadSourceGraph({ checkout, commit, config, read });
     if (graph.status === 'available') return { state: { status: 'available', reason: null }, graph, config };
     const code = graph.reason === 'Source graph not enabled' ? 'graph-not-enabled' : 'graph-absent';
```

#### 10.26 `src/workspace/bundle.mjs`

```diff
--- a/src/workspace/bundle.mjs
+++ b/src/workspace/bundle.mjs
@@ -3,5 +3,6 @@
 import { chmodSync, lstatSync, mkdirSync, mkdtempSync, renameSync, rmSync, writeFileSync } from 'node:fs';
 import { basename, dirname, join, resolve } from 'node:path';
-import { listAtCommit, readAtCommit } from '../c4/git.mjs';
+import { citedExtract } from '../c4/extract.mjs';
+import { readAtCommit } from '../c4/git.mjs';
 import { coverageGaps } from '../c4/graph.mjs';
 import { loadRegistries } from '../c4/registry.mjs';
@@ -134,6 +135,6 @@
 }

-export function buildBundle({ divisionRoot, catalogCommit, registryCommit = null, checkouts }) {
-  const snapshot = loadSnapshot({ divisionRoot, catalogCommit, checkouts });
+export function buildBundle({ divisionRoot, catalogCommit, registryCommit = null }) {
+  const snapshot = loadSnapshot({ divisionRoot, catalogCommit });
   if (snapshot.catalog.schemaVersion !== 1) throw new Error('unsupported catalog schema');
   const registry = registryCommit ? loadRegistries({ divisionRoot, registryCommit, snapshot }) : null;
@@ -156,17 +157,9 @@
   const sources = [];
   for (const source of snapshot.sources.values()) {
-    const { id, commit, checkout, config, graphState } = source;
+    const { id, commit, graphState } = source;
     const available = graphState.status === 'available';
     sources.push({ id, commit, graphSchemaVersion: available ? graphState.schemaVersion : null, graphStatus: graphState.status });
-    include('graphConfig', id, 'ontology.config.json', pinnedBytes(checkout, commit, 'ontology.config.json', false));
-    if (available) {
-      for (const path of listAtCommit(checkout, commit, config.sourceGraph.root)) {
-        if (path.endsWith('.ttl')) include('graphTurtle', id, path, pinnedBytes(checkout, commit, path));
-      }
-      for (const evidence of graphState.evidence.values()) {
-        // Evidence records often share a file; its pinned bytes are the same, so read it once.
-        if (files.has(JSON.stringify(['graphEvidence', id, evidence.path]))) continue;
-        include('graphEvidence', id, evidence.path, pinnedBytes(checkout, commit, evidence.path));
-      }
+    for (const path of new Set([...graphState.evidence.values()].map(evidence => evidence.path))) {
+      include('graphEvidence', id, path, citedExtract(source, path));
     }
   }
@@ -177,6 +170,5 @@
     for (const { identityEvidence } of registry.bindings) {
       const source = snapshot.sources.get(identityEvidence.sourceId);
-      include('graphEvidence', source.id, identityEvidence.path,
-        pinnedBytes(source.checkout, source.commit, identityEvidence.path));
+      include('graphEvidence', source.id, identityEvidence.path, citedExtract(source, identityEvidence.path));
     }
   }
```

### Steps

- [ ] **Step 1:** Write the test files above. Run `node --test test/snapshot-from-division.test.mjs test/c4-*.test.mjs test/impact-*.test.mjs test/workspace-bundle.test.mjs`. Expected: FAIL, because `src/c4/extract.mjs` does not exist.
- [ ] **Step 2:** Write the code. Run the same command. Expected: PASS.
- [ ] **Step 3:** Review the staged diff, then commit `feat: build snapshots from the division repository alone` and push.
- [ ] **Step 4:** Run `node --test test/acceptance/c4.test.mjs test/acceptance/relationships.test.mjs`. Expected: PASS.
- [ ] **Step 5:** Run `git status --short test/impact-corpus`. Expected: only `export-bundles.mjs` was part of this task. If any expected output had to change, stop: that is a regression against B12.

---

## Task 11: Publish from a clone (B11)

The workspace commands lose `--checkout`, and it is refused rather than ignored, so an old script fails with a clear message. The README, the guide and the C4 runbook drop the checkouts, and the guide gives the upgrade order.

### Files

#### 11.1 `test/source-graph-docs.test.mjs`

```diff
--- a/test/source-graph-docs.test.mjs
+++ b/test/source-graph-docs.test.mjs
@@ -20,2 +20,8 @@
   for (const path of ['AGENTS.md', 'GOVERNANCE.md', 'README.md']) assert.match(read(path), /knowledge graph[\s\S]{0,30}lines that graph cites/, path);
 });
+
+test('B11: the README no longer asks for source checkouts to publish or to run the C4 commands', () => {
+  const readme = read('README.md');
+  assert.doesNotMatch(readme, /--division-root <dir> --checkout/);
+  assert.doesNotMatch(readme, /npm run c4 .*--checkout/);
+});
```

#### 11.2 `test/workspace-publish.test.mjs`

```diff
--- a/test/workspace-publish.test.mjs
+++ b/test/workspace-publish.test.mjs
@@ -62,11 +62,12 @@
   assert.equal(parseArgs(['activate', digest]).command, 'activate');
   assert.equal(parseArgs(['--bundle', 'b', '--manifest', digest, '--stage-only']).stageOnly, true);
-  const division = parseArgs(['--division-root', 'd', '--checkout', 'o/r=/abs', '--compose-file', 'x.yml']);
-  assert.deepEqual([...division.checkouts], [['o/r', '/abs']]);
+  const division = parseArgs(['--division-root', 'd', '--catalog-commit', 'c', '--compose-file', 'x.yml']);
+  assert.equal(division.catalogCommit, 'c');
   assert.deepEqual(division.composeFiles, ['x.yml']);
   assert.throws(() => parseArgs(['--bundle', 'b']), /go together/);
-  assert.throws(() => parseArgs(['--checkout', 'o/r=/abs']), /need --division-root/);
+  assert.throws(() => parseArgs(['--catalog-commit', 'c']), /need --division-root/);
   assert.throws(() => parseArgs(['activate', digest, '--stage-only']), /unknown/);
-  assert.throws(() => parseArgs(['--checkout']), /missing value/);
+  assert.throws(() => parseArgs(['--bundle']), /missing value/);
+  assert.throws(() => parseArgs(['--division-root', 'd', '--checkout', 'o/r=/abs']), /unknown or repeated argument --checkout/);
 });

@@ -78,5 +79,5 @@
     const staged = fakeDocker();
     const id = await publish({ ...quiet, runner: staged.runner, projectName: 'demo-project', stageOnly: true,
-      divisionRoot: fixture.divisionRoot, checkouts: fixture.checkouts, registryCommit: fixture.commit });
+      divisionRoot: fixture.divisionRoot, registryCommit: fixture.commit });
     assert.match(id, /^[a-f0-9]{64}$/);
     assert.deepEqual(staged.steps(), [['bucket-init'], ['upload', '/bundle'], ['stage', id]]);
@@ -87,5 +88,5 @@
     const full = fakeDocker();
     assert.equal(await publish({ ...quiet, runner: full.runner, divisionRoot: fixture.divisionRoot,
-      checkouts: fixture.checkouts, registryCommit: fixture.commit }), id);
+      registryCommit: fixture.commit }), id);
     assert.deepEqual(full.steps().at(-1), ['activate', id]);
   } finally {
```

#### 11.3 `src/workspace/bundle-cli.mjs`

```diff
--- a/src/workspace/bundle-cli.mjs
+++ b/src/workspace/bundle-cli.mjs
@@ -1,8 +1,6 @@
-import { isAbsolute } from 'node:path';
 import { buildBundle, writeBundle } from './bundle.mjs';

 function parse(argv) {
-  const checkouts = new Map();
-  const args = { divisionRoot: process.cwd(), checkouts };
+  const args = { divisionRoot: process.cwd() };
   const flags = new Map([['--catalog-commit', 'catalogCommit'], ['--registry-commit', 'registryCommit'],
     ['--output', 'output']]);
@@ -11,13 +9,5 @@
     const value = argv[i + 1];
     if (!value || value.startsWith('--')) throw new Error(`missing value for ${flag}`);
-    if (flag === '--checkout') {
-      const delimiter = value.indexOf('=');
-      const sourceId = value.slice(0, delimiter);
-      const directory = value.slice(delimiter + 1);
-      if (delimiter < 1 || !isAbsolute(directory) || checkouts.has(sourceId)) {
-        throw new Error('--checkout requires a unique owner/repo=/absolute/path');
-      }
-      checkouts.set(sourceId, directory);
-    } else if (flags.has(flag) && !Object.hasOwn(args, flags.get(flag))) {
+    if (flags.has(flag) && !Object.hasOwn(args, flags.get(flag))) {
       args[flags.get(flag)] = value;
     } else {
```

#### 11.4 `src/workspace/publish.mjs`

```diff
--- a/src/workspace/publish.mjs
+++ b/src/workspace/publish.mjs
@@ -2,5 +2,5 @@
 import { chmodSync, existsSync, lstatSync, mkdtempSync, readdirSync, rmSync, statSync, writeFileSync } from 'node:fs';
 import { tmpdir } from 'node:os';
-import { delimiter, dirname, isAbsolute, join, resolve } from 'node:path';
+import { delimiter, dirname, join, resolve } from 'node:path';
 import { fileURLToPath, pathToFileURL } from 'node:url';
 import { setTimeout as delay } from 'node:timers/promises';
@@ -120,10 +120,10 @@
 async function sampleBundle(directory, profile) {
   const { setup } = await import('../../test/fixtures/representative/setup.mjs');
-  const { divisionRoot, commit, checkouts } = await setup(join(directory, 'checkouts'), { profile });
-  return { divisionRoot, catalogCommit: commit, registryCommit: commit, checkouts };
+  const { divisionRoot, commit } = await setup(join(directory, 'checkouts'), { profile });
+  return { divisionRoot, catalogCommit: commit, registryCommit: commit };
 }

-// Publishes one of: a built bundle ({ bundle, manifest }), a division root with its source checkouts
-// ({ divisionRoot, checkouts, catalogCommit?, registryCommit? }), or the built-in sample data (neither).
+// Publishes one of: a built bundle ({ bundle, manifest }), a clone of a division repository
+// ({ divisionRoot, catalogCommit?, registryCommit? }), or the built-in sample data (neither).
 // Returns the manifest digest. With stageOnly the active snapshot is left unchanged.
 export async function publish(options = {}) {
@@ -140,6 +140,5 @@
       const catalogCommit = options.catalogCommit ??
         execFileSync('git', ['rev-parse', 'HEAD'], { cwd: divisionRoot, encoding: 'utf8' }).trim();
-      source = { divisionRoot: resolve(divisionRoot), catalogCommit, registryCommit: options.registryCommit ?? null,
-        checkouts: new Map(options.checkouts ?? []) };
+      source = { divisionRoot: resolve(divisionRoot), catalogCommit, registryCommit: options.registryCommit ?? null };
     } else {
       const env = options.env ?? process.env;
@@ -158,10 +157,10 @@
   workspace:publish [options]                                   publish the built-in sample data
   workspace:publish --bundle <dir> --manifest <digest> [options] publish a built bundle
-  workspace:publish --division-root <dir> --checkout owner/repo=<abs path> ... [--catalog-commit <sha>] [--registry-commit <sha>] [options]
+  workspace:publish --division-root <dir> [--catalog-commit <sha>] [--registry-commit <sha>] [options]
   workspace:publish activate <digest> [--compose-file <file>]
 Options: --stage-only, --compose-file <file> (repeatable)`;

 export function parseArgs(argv) {
-  const args = { composeFiles: [], checkouts: new Map() };
+  const args = { composeFiles: [] };
   const values = new Map([['--bundle', 'bundle'], ['--manifest', 'manifest'], ['--division-root', 'divisionRoot'],
     ['--catalog-commit', 'catalogCommit'], ['--registry-commit', 'registryCommit']]);
@@ -183,12 +182,4 @@
     if (flag === '--compose-file') {
       args.composeFiles.push(value);
-    } else if (flag === '--checkout' && !args.command) {
-      const split = value.indexOf('=');
-      const id = value.slice(0, split);
-      const directory = value.slice(split + 1);
-      if (split < 1 || !isAbsolute(directory) || args.checkouts.has(id)) {
-        throw new Error('--checkout requires a unique owner/repo=/absolute/path');
-      }
-      args.checkouts.set(id, directory);
     } else if (values.has(flag) && !args.command && !Object.hasOwn(args, values.get(flag))) {
       args[values.get(flag)] = value;
@@ -200,6 +191,6 @@
     throw new Error('--bundle and --manifest go together');
   }
-  if (!args.divisionRoot && (args.checkouts.size || args.catalogCommit || args.registryCommit)) {
-    throw new Error('--checkout, --catalog-commit and --registry-commit need --division-root');
+  if (!args.divisionRoot && (args.catalogCommit || args.registryCommit)) {
+    throw new Error('--catalog-commit and --registry-commit need --division-root');
   }
   return args;
```

#### 11.5 `src/workspace/seed-fixture.mjs`

```diff
--- a/src/workspace/seed-fixture.mjs
+++ b/src/workspace/seed-fixture.mjs
@@ -7,6 +7,6 @@
 // DIVISION_FIXTURE_PROFILE=demo seeds the richer demo content; the default stays the standard fixture.
 const profile = process.env.DIVISION_FIXTURE_PROFILE || 'standard';
-const { divisionRoot, commit, checkouts } = await setup(resolve(directory), { profile });
-const bundle = buildBundle({ divisionRoot, catalogCommit: commit, registryCommit: commit, checkouts });
+const { divisionRoot, commit } = await setup(resolve(directory), { profile });
+const bundle = buildBundle({ divisionRoot, catalogCommit: commit, registryCommit: commit });
 writeBundle(bundle, resolve(output));
 process.stdout.write(bundle.id + '\n');
```

#### 11.6 `README.md`

````diff
--- a/README.md
+++ b/README.md
@@ -54,5 +54,5 @@
 `demo:up` prints the address (default `http://workspace.localhost:8087`; set `WORKSPACE_PORT` to change it) and the file holding the generated passwords for `workspace-manager` and `workspace-reader`. It stays running until `demo:down`.

-To publish to a running local workspace yourself, use `npm run workspace:publish --` with no arguments for the sample data, `--bundle <dir> --manifest <digest>` for a built bundle, or `--division-root <dir> --checkout owner/repo=<absolute path> ...` to build one from a division and its source checkouts (`--catalog-commit` defaults to the division's `HEAD`). The publisher container reads a supplied `--bundle` as another user, so every folder in it must be readable and searchable by other users (for example `0755`) and every file readable by them (for example `0644`). The command makes the top folder readable itself but changes nothing inside it: it stops before calling Docker and names the first path that needs a wider mode. Bundles the command builds itself already have these modes. Add `--stage-only` to stage without switching, then `npm run workspace:publish -- activate <digest>` to switch. `--compose-file` (repeatable) or `COMPOSE_FILE` adds overlays to the same project, and `COMPOSE_PROJECT_NAME` selects it. Tooling can import `publish` and `activate` from `src/workspace/publish.mjs`; both return the manifest digest.
+To publish to a running local workspace yourself, use `npm run workspace:publish --` with no arguments for the sample data, `--bundle <dir> --manifest <digest>` for a built bundle, or `--division-root <dir>` to build one from a clone of a division repository (`--catalog-commit` defaults to its `HEAD`). It needs no source checkout or source access. The publisher container reads a supplied `--bundle` as another user, so every folder in it must be readable and searchable by other users (for example `0755`) and every file readable by them (for example `0644`). The command makes the top folder readable itself but changes nothing inside it: it stops before calling Docker and names the first path that needs a wider mode. Bundles the command builds itself already have these modes. Add `--stage-only` to stage without switching, then `npm run workspace:publish -- activate <digest>` to switch. `--compose-file` (repeatable) or `COMPOSE_FILE` adds overlays to the same project, and `COMPOSE_PROJECT_NAME` selects it. Tooling can import `publish` and `activate` from `src/workspace/publish.mjs`; both return the manifest digest.

 The demo builds its own division repository, so it skips the real registration step: a reviewed `sources.json` entry followed by the scheduled sync and catalog pull request. See [Contribute](#contribute) for that path.
@@ -77,15 +77,15 @@
 Run `npm run --silent acceptance:c4` after `npm ci` to exercise the pilot with synthetic sources. The runner creates its own fixtures and runs the repository tests and C4 acceptance checks. See the [C4 acceptance instructions](docs/features/c4-diagrams-from-source-knowledge-graphs/05-acceptance.md#automated-reruns).

-The local pilot reads a published catalog commit, reviewed mapping and binding commit, and clean checkouts for every catalog source. Its JSON and Markdown reports retain evidence and gaps; they do not decide impact or approve a request. Graph-backed paths require a source graph at the catalog-pinned commit. The template’s mapping and binding registries start empty.
+The local pilot reads a published catalog commit and a reviewed mapping and binding commit from this repository. It needs no source checkout. Its JSON and Markdown reports retain evidence and gaps; they do not decide impact or approve a request. Graph-backed paths require a source graph at the catalog-pinned commit. The template’s mapping and binding registries start empty.

-Use Node.js 20 or newer. Supply `--catalog-commit`, `--registry-commit`, an absolute `--checkout owner/repo=/path` for every source, and `--output /path/outside/repositories` to each command. For example:
+Use Node.js 20 or newer. Supply `--catalog-commit`, `--registry-commit` and `--output /path/outside/repositories` to each command. For example:

 ```bash
-npm run c4 -- search --catalog-commit <sha> --registry-commit <sha> --checkout owner/repo=/absolute/checkout --output /absolute/output --query "change description"
-npm run c4 -- paths --catalog-commit <sha> --registry-commit <sha> --checkout owner/repo=/absolute/checkout --output /absolute/output --start owner/repo=https://example.org/node
-npm run c4 -- view --catalog-commit <sha> --registry-commit <sha> --checkout owner/repo=/absolute/checkout --output /absolute/output --focus owner/repo=https://example.org/node --level context
+npm run c4 -- search --catalog-commit <sha> --registry-commit <sha> --output /absolute/output --query "change description"
+npm run c4 -- paths --catalog-commit <sha> --registry-commit <sha> --output /absolute/output --start owner/repo=https://example.org/node
+npm run c4 -- view --catalog-commit <sha> --registry-commit <sha> --output /absolute/output --focus owner/repo=https://example.org/node --level context
 ```

-View levels are `context`, `container`, `component` and `code`. `assessment-init` takes `--request-id` and `--description-file`; edit the generated JSON to record findings, then use `assessment-render --input FILE`. `feedback-render --input FILE --assessment-file FILE` renders a separate feedback record tied to the validated assessment digest. These commands also require the shared snapshot and checkout flags. To cite an inspected-code view in an assessment, include its digest in `viewIds` and supply its saved JSON using repeatable `--view-input FILE` on assessment and feedback rendering. `view` accepts an optional `--supplement FILE` for architect-inspected code evidence.
+View levels are `context`, `container`, `component` and `code`. `assessment-init` takes `--request-id` and `--description-file`; edit the generated JSON to record findings, then use `assessment-render --input FILE`. `feedback-render --input FILE --assessment-file FILE` renders a separate feedback record tied to the validated assessment digest. These commands also require the shared snapshot flags. To cite an inspected-code view in an assessment, include its digest in `viewIds` and supply its saved JSON using repeatable `--view-input FILE` on assessment and feedback rendering. `view` accepts an optional `--supplement FILE` for architect-inspected code evidence. The inspected file is checked whole, so a command that names one also needs `--checkout owner/repo=/absolute/path`, a clean checkout of that file's source at the catalog commit.

 ## Features and project narrative
````

#### 11.7 `deploy/workspace/graph-regression/seed-large-graph-fixture.mjs`

```diff
--- a/deploy/workspace/graph-regression/seed-large-graph-fixture.mjs
+++ b/deploy/workspace/graph-regression/seed-large-graph-fixture.mjs
@@ -137,5 +137,5 @@
   await runCli(['build', '--checkout', `${id}=${path}`], { root: divisionRoot });
   const revision = commit(divisionRoot);
-  const bundle = buildBundle({ divisionRoot, catalogCommit: revision, registryCommit: revision, checkouts: new Map([[id, path]]) });
+  const bundle = buildBundle({ divisionRoot, catalogCommit: revision, registryCommit: revision });
   writeBundle(bundle, resolve(bundleDirectory));
   put(root, 'fixture.json', JSON.stringify({ divisionRoot, commit: revision, checkouts: { [id]: path }, seed }, null, 2) + '\n');
```

#### 11.8 `docs/features/c4-diagrams-from-source-knowledge-graphs/05-runbook.md`

````diff
--- a/docs/features/c4-diagrams-from-source-knowledge-graphs/05-runbook.md
+++ b/docs/features/c4-diagrams-from-source-knowledge-graphs/05-runbook.md
@@ -5,7 +5,7 @@
 ## Deploy

-The pilot is a local Node.js CLI, not a hosted service. Install Node.js 20 or later and Git. In a clean checkout of the reviewed division revision, run `npm ci` and `npm test`. Obtain a clean checkout of every source listed in the published `dist/catalog.json`; each checkout must have the configured `origin` and contain the recorded source commit. Preserve access to those commits. Do not store credentials in command arguments or files.
+The pilot is a local Node.js CLI, not a hosted service. Install Node.js 20 or later and Git. In a clean checkout of the reviewed division revision, run `npm ci` and `npm test`. The commands read the published commit of this repository and need no source checkout. Do not store credentials in command arguments or files.

-Choose the published division catalog commit and the reviewed mapping and binding commit. The latter contains `c4/mappings.json` and `c4/bindings.json`. Select an absolute output directory outside the division and source checkouts. Repeat `--checkout owner/repo=/absolute/path` for every source. Keep the catalog and registry commits, source paths, Node version and division revision with the pilot record. Production registries initially contain no mappings or bindings; a missing source graph is reported as a gap.
+Choose the published division catalog commit and the reviewed mapping and binding commit. The latter contains `c4/mappings.json` and `c4/bindings.json`. Select an absolute output directory outside the division checkout. To cite code you inspected with `--supplement`, also pass `--checkout owner/repo=/absolute/path` for that source: a clean checkout with the configured `origin` that contains the recorded source commit. Keep the catalog and registry commits, Node version and division revision with the pilot record. Production registries initially contain no mappings or bindings; a missing source graph is reported as a gap.

 For acceptance, use the M4 Mini. Run `npm ci && npm run --silent acceptance:c4` from the repository root. The command prints the machine, Node version, revision and any discrepancies. It creates and cleans up the synthetic sources automatically. Record the result as synthetic acceptance coverage. Open the [report inspection instructions](05-acceptance.md#inspect-reports-on-demand) to investigate a discrepancy. The pilot waives a repeat on a second machine.
@@ -16,7 +16,7 @@

 ```sh
-npm run c4 -- search --catalog-commit <catalog-sha> --registry-commit <registry-sha> --checkout owner/repo=/absolute/source --output /absolute/output --query 'change description'
-npm run c4 -- paths --catalog-commit <catalog-sha> --registry-commit <registry-sha> --checkout owner/repo=/absolute/source --output /absolute/output --start owner/repo=https://example.org/node
-npm run c4 -- view --catalog-commit <catalog-sha> --registry-commit <registry-sha> --checkout owner/repo=/absolute/source --output /absolute/output --focus owner/repo=https://example.org/node --level context
+npm run c4 -- search --catalog-commit <catalog-sha> --registry-commit <registry-sha> --output /absolute/output --query 'change description'
+npm run c4 -- paths --catalog-commit <catalog-sha> --registry-commit <registry-sha> --output /absolute/output --start owner/repo=https://example.org/node
+npm run c4 -- view --catalog-commit <catalog-sha> --registry-commit <registry-sha> --output /absolute/output --focus owner/repo=https://example.org/node --level context
 ```

@@ -25,3 +25,3 @@
 ## Recover

-If a command fails, retain its error and verify the supplied commits exist, every checkout is clean and points to the configured origin, every source is present, and the output directory is outside all checkouts. Missing graph coverage is a knowledge gap, not proof of no impact. Restore an inaccessible pinned source commit or use a separately published snapshot; never substitute a newer commit silently. If mappings or bindings are invalid, return to the previously reviewed registry commit or seek a reviewed correction. To roll back the CLI, use a separate clean checkout of the previous reviewed division revision and reinstall its dependencies; retain the original catalog and registry commits and output for audit. Rerun the health check and reproduce the report with its original inputs.
+If a command fails, retain its error and verify the supplied commits exist, any checkout you passed is clean and points to the configured origin, and the output directory is outside every repository. Missing graph coverage is a knowledge gap, not proof of no impact. A catalog commit published before source graphs were collected is refused: run the catalog sync and use the commit it produces. Never substitute a newer commit silently. If mappings or bindings are invalid, return to the previously reviewed registry commit or seek a reviewed correction. To roll back the CLI, use a separate clean checkout of the previous reviewed division revision and reinstall its dependencies; retain the original catalog and registry commits and output for audit. Rerun the health check and reproduce the report with its original inputs.
````

#### 11.9 `docs/source-graphs.md`

```diff
--- a/docs/source-graphs.md
+++ b/docs/source-graphs.md
@@ -42,4 +42,6 @@
 Only cited lines are collected, not whole files. The build checks each blob id and line range against the whole file before it takes the lines. The blob id identifies the source's file, so use it to match a surviving copy of that file.

+The workspace is given a copy of each cited file with the uncited lines left empty. That copy is not the source file and does not match its blob id.
+
 ## Graph status

@@ -55,2 +57,6 @@

 A `stale` source is a granted source whose last import failed or whose access was removed. It keeps its last published ontology, graph and cited lines.
+
+## Upgrading a division
+
+Merge the template change, let one catalog sync run and merge, then publish a workspace snapshot from the commit it produces. Until then the running workspace keeps its current snapshot.
```

### Steps

- [ ] **Step 1:** Write the test files above. Run `node --test test/workspace-publish.test.mjs test/source-graph-docs.test.mjs`. Expected: FAIL, because `--checkout` is still accepted and the README still asks for it.
- [ ] **Step 2:** Write the code. Run the same command. Expected: PASS.
- [ ] **Step 3:** Review the staged diff, then commit `feat: publish a workspace from a clone of the division repository` and push.

---

## Task 12: Export the corpus bundles again and check a running workspace

The .NET conformance tests replay the recorded outputs from exported bundles. Those bundles now hold extracts. The recorded outputs must not change.

### Files

`test/impact-corpus/objects/`, and the `manifest` ids in each `steps.json`, are written by the export script. The two files below check the new gap codes in a running workspace.

#### 12.1 `deploy/workspace/verify-source-gaps.mjs` (new)

```js
// Publishes a division whose sources have an invalid graph and uncovered evidence, then reads the gaps on the inventory page.
// Started by local/verify-source-gaps.sh, which owns the stack and its generated passwords (feature #478, B13 and B14).
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { rmSync } from 'node:fs';
import { join } from 'node:path';
import { chromium } from 'playwright';
import { publish } from '../../src/workspace/publish.mjs';
import { createFixtureDivision } from '../../test/fixtures/onboarding/fixture-division.mjs';
import { usageGraphFiles } from '../../test/fixtures/usage/source-graph.mjs';

const expected = [
  ['example/booking', 'evidence-uncovered', 'vendor/lib.ts lines 1-1 are cited from an area marked excluded: third-party code'],
  ['example/broken', 'graph-unavailable', 'Source graph is invalid: invalid Turtle in graph/graph.ttl'],
];
const division = createFixtureDivision();
const browser = await chromium.launch();
try {
  for (const [id, files] of [['example/booking', usageGraphFiles({ uncoveredEvidence: true })], ['example/broken', { ...usageGraphFiles(), 'graph/graph.ttl': 'not turtle' }]]) {
    division.addSource(id); division.commitSource(id, files); division.register(id);
  }
  await division.run('build', { log: () => {} });
  rmSync(join(division.root, 'sources'), { recursive: true });
  const git = (...args) => execFileSync('git', args, { cwd: division.root, encoding: 'utf8', stdio: ['ignore', 'pipe', 'inherit'] });
  git('init', '-q', '-b', 'main'); git('add', '-A');
  git('-c', 'user.name=Test', '-c', 'user.email=test@example.invalid', 'commit', '-qm', 'division');
  const snapshot = await publish({ divisionRoot: division.root });

  const page = await browser.newPage();
  await page.goto(`http://workspace.localhost:${process.env.WORKSPACE_PORT}`);
  await page.getByRole('button', { name: 'Sign in to the workspace' }).click();
  await page.locator('#username').fill('workspace-reader');
  await page.locator('#password').fill(process.env.WORKSPACE_DEV_READER_PASSWORD);
  await page.locator('#kc-login').click();
  await page.getByText(snapshot, { exact: true }).waitFor();
  await page.getByText(/^Coverage gaps \(/).first().click();
  const gaps = await page.locator('details li').allInnerTexts();
  for (const parts of expected) assert.ok(gaps.some(text => parts.every(part => text.includes(part))), `${parts.join(' ')} is not in:\n${gaps.join('\n')}`);
  console.log(`Snapshot ${snapshot} is active and the workspace shows:\n${gaps.join('\n')}`);
} finally {
  await browser.close();
  division.cleanup();
}
```

#### 12.2 `deploy/workspace/local/verify-source-gaps.sh` (new, executable)

```bash
#!/usr/bin/env bash
set -euo pipefail
root="$(cd "$(dirname "$0")/../../.." && pwd)"
scenario="$(mktemp -d)"
export WORKSPACE_SCENARIO_DIR="$scenario"
export WORKSPACE_VERIFY_APP_VERSION="$(git -C "$root" rev-parse --short HEAD)"
if [[ -n "$(git -C "$root" status --porcelain)" ]]; then
    WORKSPACE_VERIFY_APP_VERSION+="+working-tree"
fi
export COMPOSE_PROJECT_NAME="workspace-gaps-$(openssl rand -hex 5)"
export WORKSPACE_PORT="${WORKSPACE_PORT:-18089}"
export WORKSPACE_DB_ADMIN_PASSWORD="$(openssl rand -hex 24)"
export WORKSPACE_DB_API_PASSWORD="$(openssl rand -hex 24)"
export WORKSPACE_DB_PUBLISHER_PASSWORD="$(openssl rand -hex 24)"
export WORKSPACE_DB_INDEXER_PASSWORD="$(openssl rand -hex 24)"
export WORKSPACE_MINIO_ROOT_PASSWORD="$(openssl rand -hex 24)"
export WORKSPACE_DEV_MANAGER_PASSWORD="$(openssl rand -hex 24)"
export WORKSPACE_DEV_READER_PASSWORD="$(openssl rand -hex 24)"

compose=(docker compose --project-name "$COMPOSE_PROJECT_NAME" -f "$root/deploy/workspace/local/compose.yml")
# Verify the resolved project before creating or deleting any resources.
[[ "$COMPOSE_PROJECT_NAME" =~ ^workspace-gaps-[a-f0-9]{10}$ ]]
"${compose[@]}" config --format json | jq -e --arg name "$COMPOSE_PROJECT_NAME" '
    .name == $name and
    (.volumes | all(.[]; (.external != true) and (.name | startswith($name + "_"))))
' >/dev/null
cleanup() {
    status=$?
    trap - EXIT
    if [[ "$status" != 0 ]]; then "${compose[@]}" ps -a || true; fi
    "${compose[@]}" down --volumes --rmi local --timeout 10 >/dev/null 2>&1 || true
    rm -rf "$scenario"
    exit "$status"
}
trap cleanup EXIT

"${compose[@]}" up --build -d --wait
node "$root/deploy/workspace/verify-source-gaps.mjs"
```

### Steps

- [ ] **Step 1:** Export from an empty folder. Expected: `Exported 22 blobs and 8 manifests`.

  ```bash
  rm -r test/impact-corpus/objects && node test/impact-corpus/export-bundles.mjs
  ```

- [ ] **Step 2:** Run `git status --short test/impact-corpus`. Expected: changes under `objects/` and in `steps.json` files only, and nothing under `expected/`.
- [ ] **Step 3:** In `runtime/`, run the same `dotnet test` command as Task 9. Expected: PASS on the new bundles.
- [ ] **Step 4:** Write the two files above. Run `deploy/workspace/local/verify-source-gaps.sh`. It needs Docker and Playwright's Chromium, uses its own project name and port 18089, and removes what it created. Expected: it prints the active snapshot and a list of gaps that includes `evidence-uncovered` for `vendor/lib.ts` and `graph-unavailable` for `example/broken`.
- [ ] **Step 5:** Run `deploy/workspace/local/smoke.sh`. Expected: `Active workspace snapshot` and `Docs verified`. It then stops at `verify-browser.mjs:208` with `Cannot read properties of undefined (reading 'find')`. It does the same on `main` before this feature (review focus 10, #493). If that has been fixed by now, expect the script to finish. Any other failure belongs to this task.
- [ ] **Step 6:** Review the staged diff, then commit `test: export the impact corpus bundles with cited extracts` and push.

---

**I2 boundary.** Run `npm test` once, and fix anything that fails before going on. Post the increment handoff with `node scripts/feature.mjs handoff --feature 478 --body-file <file>`, naming I2 as done, its behaviour ids (B11, B12, B13, B14) and I3 as next. Then go straight on to the next increment.
