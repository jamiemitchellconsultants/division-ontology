# I3. Retire a source: detailed implementation plan

**Inputs:**
- [Behaviours](../../features/publish-full-source-graphs/02-behaviours.md). Delivered here: B15. Quality attributes respected: Q3.
- [Architecture](../../features/publish-full-source-graphs/03-architecture.md) and ADRs [0065](../../adr/0065-collect-source-graphs-and-cited-lines-in-dist-graphs-nq.md) to [0068](../../adr/0068-retire-sources-by-a-list-in-sources-json.md).
- [Task overview](../../superpowers/plans/publish-full-source-graphs/plan.md): read its Global constraints and Review focus first.

**Branch:** `feature/publish-full-source-graphs/dev-build`. **Start:** the I2 handoff is posted on #478.

**What works at the end:** a steward retires a registered or granted source with one reviewed line, whether or not it can still be read, and its published knowledge stays.

**How to read the files:** a new file is shown whole. A `diff` block shows the change to an existing file: apply the lines marked `+` and `-` where the lines around them match. Never stage `dist/`. The code below was run before this plan was written, and each task's own tests passed at that task. The full suite runs once, at the end of the increment.

In a linked worktree, `git add` can hang on this machine. If it does, export `GIT_CONFIG_COUNT=1 GIT_CONFIG_KEY_0=core.fsmonitor GIT_CONFIG_VALUE_0=false` first.

---

## Task 13: The retired list (B15)

Retired sources are taken out before discovery, import and classification, and added back from the committed `dist/`. They extend the carry that stale sources already have.

- `readPublishedState` takes a predicate. Its default still returns granted sources only, so the import rules do not see retired ones.
- A registered source keeps its `sources.json` entry, so its namespace and links stay in force. Without the entry, the build fails and says so.
- A retired source's URL is not resolved, because its repository may be gone (review focus 9).
- A retired granted source gets an import status row, `retired`. A registered one has no row, as today.
- A division whose only granted sources are retired builds without the source-read App.
- Usage is carried as it was. A registered source's consent is still read from `sources.json`, so removing `publishUsage` withdraws it (review focus 8).

### Files

#### 13.1 `test/retired-sources.test.mjs` (new)

```js
import test from 'node:test';
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { evaluateMergePolicy } from '../src/merge-policy.mjs';
import { runCli } from '../src/cli.mjs';
import { verifyRefresh } from '../src/verify-refresh.mjs';
import { buildBundle } from '../src/workspace/bundle.mjs';
import { coreNamespace, createFixtureDivision } from './fixtures/onboarding/fixture-division.mjs';
import { usageGraphFiles } from './fixtures/usage/source-graph.mjs';

const REGISTERED = 'example/booking', GRANTED = 'example/granted';
const quiet = { log: () => {} };
const FILES = ['combined.nq', 'graphs.nq'];

async function withRetired(run) {
  const division = createFixtureDivision();
  try {
    for (const id of [REGISTERED, GRANTED]) {
      division.addSource(id, { terms: ['StaffId'] });
      division.commitSource(id, { ...usageGraphFiles(), '.division-usage.json': '{"schemaVersion":1,"publishUsage":true}' });
    }
    mkdirSync(join(division.root, 'links'), { recursive: true });
    writeFileSync(join(division.root, 'links/booking.json'), JSON.stringify({ source: REGISTERED, links: [{ local: 'https://example.test/example-booking#StaffId', shared: `${coreNamespace}StaffId`, relation: 'exact' }] }));
    division.register(REGISTERED, { publishUsage: true, linksPath: 'links/booking.json' });
    division.grant(GRANTED);
    await division.run('build', quiet);
    await run(division);
  } finally { division.cleanup(); }
}
const source = (division, id) => division.catalog().sources.find((item) => item.id === id);
const usage = (division, id) => JSON.parse(division.dist('usage.json')).sources.find((item) => item.id === id);

test('B15: retired sources are never read, and their ontology, graph, links and usage stay as they were', () => withRetired(async (division) => {
  const before = Object.fromEntries(FILES.map((name) => [name, division.dist(name)]));
  const links = division.catalog().links, used = [REGISTERED, GRANTED].map((id) => usage(division, id)), commits = [REGISTERED, GRANTED].map((id) => source(division, id).commit);
  assert.equal(links.length, 1);
  assert.ok(used.every((entry) => entry.records.length > 0));
  for (const id of [REGISTERED, GRANTED]) { division.retire(id); division.deleteSource(id); }
  division.revoke(GRANTED);
  await division.run('build', quiet);
  for (const name of FILES) assert.equal(division.dist(name), before[name], name);
  assert.deepEqual(division.catalog().links, links);
  assert.deepEqual([REGISTERED, GRANTED].map((id) => usage(division, id)), used);
  assert.deepEqual([REGISTERED, GRANTED].map((id) => [source(division, id).retired, source(division, id).stale, source(division, id).commit, source(division, id).graph.status]), commits.map((commit) => [true, false, commit, 'available']));
  assert.deepEqual(division.catalog().importStatus, [{ source: GRANTED, status: 'retired', attemptedCommit: null, publishedCommit: commits[1] }]);
  assert.match(division.dist('catalog.md'), new RegExp(`${REGISTERED} \\| \`${commits[0]}\` \\| 1 \\| retired \\| available \\|`));
  await division.run('check', quiet);
}));

test('B15: a retired source that still changes and is still granted is not read', () => withRetired(async (division) => {
  const { commit } = source(division, GRANTED);
  division.retire(GRANTED);
  division.commitSource(GRANTED, { 'docs/ontology.ttl': 'not turtle' });
  await division.run('build', quiet);
  assert.deepEqual([source(division, GRANTED).commit, source(division, GRANTED).retired], [commit, true]);
}));

test('B15: un-retiring a source imports it like any other', () => withRetired(async (division) => {
  for (const id of [REGISTERED, GRANTED]) { division.retire(id); }
  await division.run('build', quiet);
  for (const id of [REGISTERED, GRANTED]) { division.unretire(id); division.commitSource(id, { 'src/new.ts': 'x\n' }); }
  await division.run('build', quiet);
  for (const id of [REGISTERED, GRANTED]) assert.deepEqual([source(division, id).commit, source(division, id).retired], [division.head(id), false]);
}));

test('B15: a division whose only granted source is retired builds without the source-read App', () => withRetired(async (division) => {
  division.retire(GRANTED);
  await runCli(['build', '--checkout', `${REGISTERED}=${division.urlFor(REGISTERED)}`], { root: division.root, grantProvider: null, ...quiet });
  assert.equal(source(division, GRANTED).retired, true);
}));

test('B15: a retired id that has nothing published, is repeated or lost its entry stops the build', () => withRetired(async (division) => {
  const manifest = JSON.parse(readFileSync(join(division.root, 'sources.json'), 'utf8'));
  const cases = [
    [{ ...manifest, retired: ['example/never'] }, /example\/never: a source with no published version cannot be retired/],
    [{ ...manifest, retired: [GRANTED, GRANTED] }, /duplicate retired source example\/granted/],
    [{ ...manifest, retired: GRANTED }, /retired must be a list of owner\/name ids/],
    [{ sources: [], retired: [REGISTERED] }, /example\/booking: a retired registered source keeps its sources\.json entry/],
  ];
  for (const [value, error] of cases) {
    writeFileSync(join(division.root, 'sources.json'), JSON.stringify(value));
    await assert.rejects(runCli(['build'], { root: division.root, grantProvider: division.provider, urlFor: division.urlFor, ...quiet }), error);
  }
}));

test('a steward can still withdraw a retired registered source\'s usage consent', () => withRetired(async (division) => {
  division.retire(REGISTERED);
  division.register(REGISTERED, { linksPath: 'links/booking.json' });
  await division.run('build', quiet);
  assert.deepEqual([usage(division, REGISTERED).status, usage(division, REGISTERED).records], ['not-published', []]);
}));

test('B10, B15: retiring needs a steward, and the catalog change that follows does not', () => withRetired(async (division) => {
  const decide = (changedPaths, classification) => evaluateMergePolicy({ changedPaths, classification, reviews: [], headSha: 'a'.repeat(40), stewardLogins: ['steward-one'] }).allowed;
  assert.equal(decide(['sources.json'], { mode: 'review', reasons: [] }), false);
  division.retire(REGISTERED); division.deleteSource(REGISTERED);
  const candidate = division.cloneRoot();
  await division.run('build', { root: candidate, ...quiet });
  const changedPaths = ['dist/catalog.json', 'dist/catalog.md', 'dist/usage.json'];
  const classification = await verifyRefresh({ baseRoot: division.root, candidateDist: join(candidate, 'dist'), changedPaths, grantProvider: division.provider, urlFor: division.urlFor });
  assert.equal(classification.mode, 'automatic');
  assert.equal(decide(changedPaths, classification), true);
}));

test('B15: the workspace shows a retired source, at its last commit, as a gap', () => withRetired(async (division) => {
  division.retire(REGISTERED); division.deleteSource(REGISTERED);
  await division.run('build', quiet);
  const git = (...args) => execFileSync('git', args, { cwd: division.root, encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] }).trim();
  git('init', '-q', '-b', 'main'); git('add', 'dist', 'sources.json', 'division.json');
  git('-c', 'user.name=Test', '-c', 'user.email=test@example.invalid', 'commit', '-qm', 'division');
  const bundle = buildBundle({ divisionRoot: division.root, catalogCommit: git('rev-parse', 'HEAD') });
  const { gaps } = JSON.parse(bundle.blobs.get(bundle.manifest.files.find((file) => file.role === 'projection').sha256));
  assert.deepEqual(gaps.filter((gap) => gap.code === 'source-retired'), [{ code: 'source-retired', sourceId: REGISTERED, reason: `Source is retired; its data is as last imported at commit ${source(division, REGISTERED).commit}` }]);
  assert.equal(bundle.manifest.sources.find((item) => item.id === REGISTERED).graphStatus, 'available');
}));
```

#### 13.2 `test/fixtures/onboarding/fixture-division.mjs`

```diff
--- a/test/fixtures/onboarding/fixture-division.mjs
+++ b/test/fixtures/onboarding/fixture-division.mjs
@@ -30,4 +30,5 @@
   const granted = new Set();
   const registered = new Map();
+  const retired = new Set();
   let selection = 'selected';
   let listingFailure = null;
@@ -42,4 +43,5 @@
       return { id, url: repo.dir, ref: repo.branch, ontologyPath: 'docs/ontology.ttl', namespace: repo.namespace, ...extra };
     }),
+    ...(retired.size ? { retired: [...retired] } : {}),
   }));
   writeManifest();
@@ -80,4 +82,6 @@
     // extra fields, such as { publishUsage: true }, are written on the sources.json entry as given.
     register(id, extra = {}) { registered.set(id, extra); writeManifest(); },
+    retire(id) { retired.add(id); writeManifest(); },
+    unretire(id) { retired.delete(id); writeManifest(); },
     grant(id) { granted.add(id); },
     revoke(id) { granted.delete(id); },
@@ -86,5 +90,6 @@
     urlFor: (id) => repos.get(id).dir,
     overrides: () => new Map([...repos].map(([id, { dir }]) => [id, dir])),
-    checkoutArgs: () => [...new Set([...registered.keys(), ...granted])].sort().flatMap((id) => ['--checkout', `${id}=${repos.get(id).dir}`]),
+    deleteSource(id) { rmSync(repos.get(id).dir, { recursive: true }); },
+    checkoutArgs: () => [...new Set([...registered.keys(), ...granted])].filter((id) => !retired.has(id)).sort().flatMap((id) => ['--checkout', `${id}=${repos.get(id).dir}`]),
     run: (command, { root: target = root, log } = {}) => runCli([command, ...division.checkoutArgs()], { root: target, grantProvider: provider, urlFor: division.urlFor, log }),
     cloneRoot() {
```

#### 13.3 `test/import-status-reasons.test.mjs`

```diff
--- a/test/import-status-reasons.test.mjs
+++ b/test/import-status-reasons.test.mjs
@@ -3,6 +3,6 @@
 import { REASON_CODES, STATUSES, reason, safeDetail } from '../src/import-status.mjs';

-test('status values and reason codes are the closed sets from ADR 0011', () => {
-  assert.deepEqual(STATUSES, ['current', 'invalid', 'not configured', 'access removed']);
+test('status values and reason codes are the closed sets from ADRs 0011 and 0068', () => {
+  assert.deepEqual(STATUSES, ['current', 'invalid', 'not configured', 'access removed', 'retired']);
   assert.deepEqual(REASON_CODES, ['config-missing', 'config-invalid', 'ontology-unreadable', 'ontology-invalid-turtle',
     'concept-outside-namespace', 'no-concepts', 'namespace-conflict', 'access-removed']);
```

#### 13.4 `test/source-graph-docs.test.mjs`

```diff
--- a/test/source-graph-docs.test.mjs
+++ b/test/source-graph-docs.test.mjs
@@ -18,4 +18,5 @@
   for (const path of ['README.md', 'GOVERNANCE.md']) assert.match(read(path), /docs\/source-graphs\.md/, path);
   assert.match(read('docs/agents-start-here.md'), /source-graphs\.md/);
+  assert.match(read('GOVERNANCE.md'), /## Retired sources[\s\S]*steward approval/);
   for (const path of ['AGENTS.md', 'GOVERNANCE.md', 'README.md']) assert.match(read(path), /knowledge graph[\s\S]{0,30}lines that graph cites/, path);
 });
```

#### 13.5 `src/c4/graph.mjs`

```diff
--- a/src/c4/graph.mjs
+++ b/src/c4/graph.mjs
@@ -148,4 +148,5 @@
  for(const source of snapshot.sources.values()) {
   const graph=source.graphState;
+  if(source.retired) gaps.push({code:'source-retired',sourceId:source.id,reason:`Source is retired; its data is as last imported at commit ${source.commit}`});
   if(graph?.status!=='available') {gaps.push({code:'graph-unavailable',sourceId:source.id,reason:graph?.reason??'Graph unavailable'});continue;}
   for(const c of graph.coverage ?? []) if(c.status!=='covered') gaps.push({code:'coverage-'+c.status,sourceId:source.id,coverageIri:c.iri,selector:c.selector,reason:c.reason});
```

#### 13.6 `src/c4/snapshot.mjs`

```diff
--- a/src/c4/snapshot.mjs
+++ b/src/c4/snapshot.mjs
@@ -61,5 +61,5 @@
     const cited=readCited(collected?.cited??[]);
     const relationshipNames=relationshipNamesFor({source,configEntry,declaration:cited.relationshipNames,catalog,divisionNamespace});
-    sources.set(source.id,{id:source.id,commit:source.commit,url:configEntry.url,config:cited.evidenceSelectors?{sourceGraph:{evidence:cited.evidenceSelectors}}:{},relationshipNames,cited,graphState:graphStateFor(source,collected?.statements??[],cited)});
+    sources.set(source.id,{id:source.id,commit:source.commit,retired:source.retired===true,url:configEntry.url,config:cited.evidenceSelectors?{sourceGraph:{evidence:cited.evidenceSelectors}}:{},relationshipNames,cited,graphState:graphStateFor(source,collected?.statements??[],cited)});
   }
   return {id:{catalogCommit,catalogSha256:createHash('sha256').update(raw).digest('hex'),sources:entries.map(({id,commit})=>({id,commit}))},catalog,sources};
```

#### 13.7 `src/cli.mjs`

```diff
--- a/src/cli.mjs
+++ b/src/cli.mjs
@@ -8,5 +8,5 @@
 import { collectSourceGraph, readBindingEvidence } from './collected-graphs.mjs';
 import { parseTurtle, readSourceOntology } from './rdf.mjs';
-import { loadSources, resolveSource } from './sources.mjs';
+import { loadRetired, loadSources, resolveSource } from './sources.mjs';
 import { loadDivision } from './division.mjs';
 import { checkOutputs, renderOutputs, writeOutputs } from './output.mjs';
@@ -16,5 +16,5 @@
 import { checkRelationships, formatProblem } from './relationships.mjs';
 import { readAtCommit } from './c4/git.mjs';
-import { USAGE_FILE, USAGE_KINDS, renderUsage } from './usage-format.mjs';
+import { USAGE_FILE, USAGE_KINDS, notPublished, renderUsage } from './usage-format.mjs';
 import { carryStaleUsage, kindsOutsideKit, projectSourceUsage, readPublishedUsage, registeredConsent } from './usage.mjs';

@@ -69,5 +69,12 @@
   const configuredSources = loadSources(join(root, 'sources.json'));
   const registeredIds = new Set(configuredSources.map((source) => source.id));
+  const retiredIds = loadRetired(join(root, 'sources.json'));
   const published = readPublishedState(root);
+  const retiredState = readPublishedState(root, (source) => retiredIds.has(source.id));
+  for (const id of retiredIds) {
+    if (!retiredState.has(id)) throw new Error(`${id}: a source with no published version cannot be retired`);
+    if (retiredState.get(id).origin !== 'granted' && !registeredIds.has(id)) throw new Error(`${id}: a retired registered source keeps its sources.json entry`);
+    published.delete(id);
+  }
   const publishedUsage = readPublishedUsage(root);
   const log = options.log ?? ((line) => console.error(`division ontology: ${line}`));
@@ -77,6 +84,7 @@
   }
   const discovery = grantProvider ? await discoverGrants(grantProvider, { registeredIds, excludeRepository: env.GITHUB_REPOSITORY }) : { selection: 'selected', repositories: [] };
+  discovery.repositories = discovery.repositories.filter((repository) => !retiredIds.has(repository.id));
   const discovered = new Set(discovery.repositories.map((repository) => repository.id));
-  for (const id of overrides.keys()) if (!registeredIds.has(id) && !discovered.has(id)) throw new Error(`checkout override ${id} is not in sources.json`);
+  for (const id of overrides.keys()) if (!registeredIds.has(id) && !retiredIds.has(id) && !discovered.has(id)) throw new Error(`checkout override ${id} is not in sources.json`);
   const coreQuads = parseTurtle(readFileSync(join(root, 'core/ontology.ttl'), 'utf8'), namespace);
   const sources = [];
@@ -85,5 +93,24 @@
   for (const kind of kindsOutsideKit(usageKinds)) log(`usage kinds: ${kind} is not an Ontology Kit kind`);
   const bindingEvidence = readBindingEvidence(root, log);
+  const addLinks = (source) => {
+    if (!source.linksPath) return;
+    const sourceLinks = loadLinks(join(root, source.linksPath));
+    if (sourceLinks.some((link) => link.source !== source.id)) throw new Error(`${source.linksPath}: source does not match ${source.id}`);
+    links.push(...sourceLinks);
+  };
+  const retiredRows = [];
+  for (const [id, { commit, namespace: held, quads, graph }] of retiredState) {
+    const source = configuredSources.find((item) => item.id === id), origin = source ? 'registered' : 'granted';
+    sources.push({ id, namespace: held, commit, quads, graph, origin, retired: true });
+    // A registered source's consent is in sources.json, so a steward can still withdraw it.
+    const consent = source ? registeredConsent(source) : { ok: true };
+    for (const warning of consent.warnings ?? []) log(`${id}: ${warning}`);
+    const usage = consent.ok ? carryStaleUsage(publishedUsage, id, commit) : notPublished(consent.reason);
+    usageEntries.push({ id, origin, url: source?.url ?? `https://github.com/${id}`, commit, stale: false, usage });
+    if (source) addLinks(source);
+    else retiredRows.push({ source: id, status: 'retired', attemptedCommit: null, publishedCommit: commit });
+  }
   for (const source of configuredSources) {
+    if (retiredIds.has(source.id)) continue;
     const resolved = resolveSource(source, overrides);
     try {
@@ -95,15 +122,11 @@
       const usage = projectSourceUsage({ collected: graph, consent: registeredConsent(source), log: sourceLog, usageKinds });
       usageEntries.push({ id: source.id, origin: 'registered', url: source.url, commit, stale: false, usage });
-      if (source.linksPath) {
-        const sourceLinks = loadLinks(join(root, source.linksPath));
-        if (sourceLinks.some((link) => link.source !== source.id)) throw new Error(`${source.linksPath}: source does not match ${source.id}`);
-        links.push(...sourceLinks);
-      }
+      addLinks(source);
     } finally { resolved.cleanup(); }
   }
-  const reservedNamespaces = new Map([[namespace, 'division core'], ...configuredSources.map((source) => [source.namespace, source.id])]);
+  const reservedNamespaces = new Map([[namespace, 'division core'], ...configuredSources.map((source) => [source.namespace, source.id]), ...[...retiredState].map(([id, state]) => [state.namespace, id])]);
   const outcomes = importGrantedSources({ repositories: discovery.repositories, published, urlFor: options.urlFor, checkoutOverrides: overrides, log, divisionNamespace: namespace, usageKinds, bindingEvidence });
   const granted = classifyGrantedSources({ discovery, outcomes, published, registeredIds, reservedNamespaces });
-  const { catalog, quads } = buildCatalog({ coreQuads, sources: [...sources, ...granted.sources], links, coreNamespace: namespace, importStatus: granted.rows });
+  const { catalog, quads } = buildCatalog({ coreQuads, sources: [...sources, ...granted.sources], links, coreNamespace: namespace, importStatus: [...granted.rows, ...retiredRows].sort((a, b) => (a.source < b.source ? -1 : 1)) });
   const importedUsage = new Map(outcomes.map((outcome) => [outcome.id, outcome.usage]));
   for (const source of granted.sources) {
```

#### 13.8 `src/import-status.mjs`

```diff
--- a/src/import-status.mjs
+++ b/src/import-status.mjs
@@ -4,5 +4,5 @@
 import { GRAPHS_FILE, NOT_COLLECTED, collectedStatements, parseGraphs } from './collected-graph-format.mjs';

-export const STATUSES = ['current', 'invalid', 'not configured', 'access removed'];
+export const STATUSES = ['current', 'invalid', 'not configured', 'access removed', 'retired'];
 export const REASON_CODES = ['config-missing', 'config-invalid', 'ontology-unreadable', 'ontology-invalid-turtle',
   'concept-outside-namespace', 'no-concepts', 'namespace-conflict', 'access-removed'];
@@ -99,15 +99,16 @@
 }

-// The committed dist/ is a build input: it holds the last published version of every granted source (ADR 0011).
-export function readPublishedState(root) {
+// The committed dist/ is a build input: it holds the last published version of every granted source (ADR 0011),
+// and of every retired one (ADR 0068). By default only granted sources are read.
+export function readPublishedState(root, wanted = (source) => source.origin === 'granted') {
   const catalogPath = join(root, 'dist/catalog.json');
   const published = new Map();
   if (!existsSync(catalogPath)) return published;
-  const granted = JSON.parse(readFileSync(catalogPath, 'utf8')).sources.filter((source) => source.origin === 'granted');
-  if (!granted.length) return published;
+  const sources = JSON.parse(readFileSync(catalogPath, 'utf8')).sources.filter(wanted);
+  if (!sources.length) return published;
   const all = new Parser({ format: 'N-Quads', blankNodePrefix: '' }).parse(readFileSync(join(root, 'dist/combined.nq'), 'utf8'));
   const graphsPath = join(root, 'dist', GRAPHS_FILE);
   const graphs = parseGraphs(existsSync(graphsPath) ? readFileSync(graphsPath, 'utf8') : '');
-  for (const { id, commit, namespace, graph: state = NOT_COLLECTED } of granted) {
+  for (const { id, commit, namespace, origin, graph: state = NOT_COLLECTED } of sources) {
     const graph = `urn:division-ontology:source:${encodeURIComponent(id)}:${commit}`;
     const quads = all.filter((item) => item.graph.value === graph);
@@ -115,5 +116,5 @@
     const collected = collectedStatements(graphs, id, commit);
     if (state.status === 'available' && !collected) throw new Error(`${id}: published source graph is missing from dist/${GRAPHS_FILE}`);
-    published.set(id, { commit, namespace, quads, graph: { state, statements: [], cited: [], ...collected } });
+    published.set(id, { commit, namespace, origin, quads, graph: { state, statements: [], cited: [], ...collected } });
   }
   return published;
```

#### 13.9 `src/sources.mjs`

```diff
--- a/src/sources.mjs
+++ b/src/sources.mjs
@@ -20,4 +20,19 @@
 }

+const SOURCE_ID = /^[\w.-]+\/[\w.-]+$/;
+
+/**
+ * The sources a steward has retired (feature #478, ADR 0068): the build carries their published data and never reads them.
+ * @param {string} manifestPath The path of sources.json.
+ * @returns {Set<string>} Their ids; empty when the file has no retired list.
+ */
+export function loadRetired(manifestPath) {
+  const { retired = [] } = JSON.parse(readFileSync(manifestPath, 'utf8'));
+  if (!Array.isArray(retired) || retired.some((id) => typeof id !== 'string' || !SOURCE_ID.test(id))) throw new Error('sources.json retired must be a list of owner/name ids');
+  const duplicate = retired.find((id, index) => retired.indexOf(id) !== index);
+  if (duplicate) throw new Error(`duplicate retired source ${duplicate}`);
+  return new Set(retired);
+}
+
 export function loadSources(manifestPath) {
   const manifest = JSON.parse(readFileSync(manifestPath, 'utf8'));
@@ -25,11 +40,13 @@
     throw new Error('sources.json requires a sources array');
   }
+  const retired = loadRetired(manifestPath);
   const seen = new Set();
   for (const source of manifest.sources) {
-    if (!source || typeof source.id !== 'string' || !/^[\w.-]+\/[\w.-]+$/.test(source.id)) throw new Error('source id must be owner/name');
+    if (!source || typeof source.id !== 'string' || !SOURCE_ID.test(source.id)) throw new Error('source id must be owner/name');
     if (seen.has(source.id)) throw new Error(`duplicate source ${source.id}`);
     seen.add(source.id);
     if (typeof source.url !== 'string' || !source.url) throw new Error(`${source.id}: url is required`);
-    const identity = sourceIdentity(source.url);
+    // A retired source's repository may be gone, so its url is not resolved.
+    const identity = retired.has(source.id) ? '' : sourceIdentity(source.url);
     if (identity.startsWith('github.com/') && identity.slice('github.com/'.length).toLowerCase() !== source.id.toLowerCase()) throw new Error(`${source.id}: url identifies a different GitHub repository`);
     if (typeof source.ref !== 'string' || !source.ref) throw new Error(`${source.id}: ref is required`);
```

#### 13.10 `GOVERNANCE.md`

```diff
--- a/GOVERNANCE.md
+++ b/GOVERNANCE.md
@@ -31,4 +31,8 @@
 The catalog records source commits so readers can judge freshness. The division publishes every concept and description of each registered or granted source, its knowledge graph and the lines that graph cites, to everyone who can read this repository, which is everyone when the repository is public. A private source may join only when its owner accepts that its ontology, knowledge graph and cited lines become readable by everyone who can read this repository. [Source graphs in the division repository](docs/source-graphs.md) says what is collected. New private sources need an administrator to expand the reader App installation; source registration never gives the agent repository access by itself.

+## Retired sources
+
+A steward retires a source by adding its id to the `retired` list in `sources.json`, and brings it back by removing the id. Both are changes to `sources.json`, so they merge only with current steward approval. The build never reads a retired source. It keeps the source's last published ontology, knowledge graph, cited lines, reviewed links and usage. [Source graphs in the division repository](docs/source-graphs.md#retiring-a-source) gives the steps.
+
 ## Usage

```

#### 13.11 `docs/source-graphs.md`

````diff
--- a/docs/source-graphs.md
+++ b/docs/source-graphs.md
@@ -56,5 +56,15 @@
 A missing or invalid graph never stops the source's ontology from being published. No older graph stands in for an invalid one. The next build after the graph is fixed collects it again.

-A `stale` source is a granted source whose last import failed or whose access was removed. It keeps its last published ontology, graph and cited lines.
+A `stale` source is a granted source whose last import failed or whose access was removed. A `retired` source is one a steward has retired. Both keep their last published ontology, graph and cited lines.
+
+## Retiring a source
+
+Add the source's id to the `retired` list in `sources.json`, in a steward-reviewed pull request:
+
+```json
+{ "sources": [], "retired": ["owner/name"] }
+```
+
+Keep a registered source's own entry and its links file. From the next build, the source is not read, and everything last published from it stays. The source must have been published at least once. To bring it back, remove its id from the list.

 ## Upgrading a division
````

### Steps

- [ ] **Step 1:** Write the test files above. Run `node --test test/retired-sources.test.mjs test/import-status-reasons.test.mjs test/source-graph-docs.test.mjs`. Expected: FAIL, because the `retired` list is ignored.
- [ ] **Step 2:** Write the code. Run the same command. Expected: PASS.
- [ ] **Step 3:** Review the staged diff, then commit `feat: retire sources and keep what they published` and push.
- [ ] **Step 4:** Run `node --test test/acceptance/onboarding.test.mjs`. Expected: PASS.

---

**I3 boundary.** Run `npm test` once, and fix anything that fails before going on. Post the increment handoff with `node scripts/feature.mjs handoff --feature 478 --body-file <file>`, naming I3 as done, its behaviour ids (B15) and I4 as next. Then go straight on to the next increment.
