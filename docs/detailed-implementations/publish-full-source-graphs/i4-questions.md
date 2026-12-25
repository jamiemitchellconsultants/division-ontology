# I4. Questions from a clone alone: detailed implementation plan

**Inputs:**
- [Behaviours](../../features/publish-full-source-graphs/02-behaviours.md). Delivered here: B6, B7, B8 and B16. Quality attributes respected: Q1 and Q2.
- [Architecture](../../features/publish-full-source-graphs/03-architecture.md) and ADRs [0065](../../adr/0065-collect-source-graphs-and-cited-lines-in-dist-graphs-nq.md) to [0068](../../adr/0068-retire-sources-by-a-list-in-sources-json.md).
- [Task overview](../../superpowers/plans/publish-full-source-graphs/plan.md): read its Global constraints and Review focus first.

**Branch:** `feature/publish-full-source-graphs/dev-build`. **Start:** the I3 handoff is posted on #478.

**What works at the end:** the guide gives six queries that are ready to run, and tests prove their exact answers from a clone alone, before and after a source is retired and deleted.

**How to read the files:** a new file is shown whole. A `diff` block shows the change to an existing file: apply the lines marked `+` and `-` where the lines around them match. Never stage `dist/`. The code below was run before this plan was written, and each task's own tests passed at that task. The full suite runs once, at the end of the increment.

In a linked worktree, `git add` can hang on this machine. If it does, export `GIT_CONFIG_COUNT=1 GIT_CONFIG_KEY_0=core.fsmonitor GIT_CONFIG_VALUE_0=false` first.

---

## Task 14: Linked representative sources

The `linked` profile is the demo with one extra graph file in each source, which makes one existing node denote that source's own `Order`, and with reviewed links for Ecommerce and Warehouse. The links are `specializes`, because `exact` needs equal labels. The `standard` and `demo` profiles must not change by a byte.

### Files

#### 14.1 `test/fixtures/isolated.mjs` (new)

```js
import net from 'node:net';

/** Runs something with every network connection refused, for this process and the git commands it starts (Q2). */
export async function withoutNetwork(run) {
  const { connect } = net.Socket.prototype, protocol = process.env.GIT_ALLOW_PROTOCOL;
  const refuse = () => { throw new Error('this test must not use the network'); };
  net.Socket.prototype.connect = refuse;
  process.env.GIT_ALLOW_PROTOCOL = 'none';
  try { return await run(); } finally {
    net.Socket.prototype.connect = connect;
    if (protocol === undefined) delete process.env.GIT_ALLOW_PROTOCOL; else process.env.GIT_ALLOW_PROTOCOL = protocol;
  }
}
```

#### 14.2 `test/fixtures/representative/demo-profile.mjs`

```diff
--- a/test/fixtures/representative/demo-profile.mjs
+++ b/test/fixtures/representative/demo-profile.mjs
@@ -17,5 +17,11 @@

 export const DEMO_PROFILE = 'demo';
-export const PROFILES = ['standard', DEMO_PROFILE];
+/** The demo with a node in each source that denotes its own Order, and reviewed links for two of them (feature #478). */
+export const LINKED_PROFILE = 'linked';
+export const PROFILES = ['standard', DEMO_PROFILE, LINKED_PROFILE];
+/** The node that denotes each source's Order in the linked profile. */
+export const ORDER_NODES = new Map([['ecommerce', 'component'], ['warehouse', 'order-intake'], ['accounting', 'component']]);
+/** The sources whose Order is linked to the shared BusinessOrder in the linked profile. */
+export const LINKED_ORDERS = ['ecommerce', 'warehouse'];

 // ---------------------------------------------------------------------------------------------
```

#### 14.3 `test/fixtures/representative/setup.mjs`

```diff
--- a/test/fixtures/representative/setup.mjs
+++ b/test/fixtures/representative/setup.mjs
@@ -5,5 +5,5 @@
 import { Writer, DataFactory } from 'n3';
 import { runCli } from '../../../src/cli.mjs';
-import { DEMO_PROFILE, PROFILES, demoSystems, demoOntology, writeDemoSource } from './demo-profile.mjs';
+import { DEMO_PROFILE, LINKED_ORDERS, LINKED_PROFILE, ORDER_NODES, PROFILES, demoSystems, demoOntology, writeDemoSource } from './demo-profile.mjs';

 const { namedNode, literal, quad } = DataFactory;
@@ -38,5 +38,5 @@
 export async function setup(directory, { profile = 'standard' } = {}) {
   if(!PROFILES.includes(profile)) throw new Error(`Unknown fixture profile ${profile}; use ${PROFILES.join(' or ')}`);
-  const demo=profile===DEMO_PROFILE;
+  const linked=profile===LINKED_PROFILE, demo=linked || profile===DEMO_PROFILE;
   const root=resolve(directory); mkdirSync(root); put(root,'.fixture-marker',marker);
   try {
@@ -49,6 +49,7 @@
       const info=graph(path,d,demo);
       if(demo) { const extra=writeDemoSource(path,demoSystems.get(d.name),{id,base:info.base}); demoMappings.push(...extra.mappings); demoBindings.push(...extra.bindings); }
+      if(linked) put(path,'graph/terms.ttl',`<${info.base}${ORDER_NODES.get(d.name)}> <${K}denotes> <${namespace}Order> .\n`);
       commit(path); data.push({...d,id,...info}); checkouts.set(id,path);
-      sources.push({id,url,ref:'main',ontologyPath:'docs/ontology.ttl',namespace});
+      sources.push({id,url,ref:'main',ontologyPath:'docs/ontology.ttl',namespace,...(linked && LINKED_ORDERS.includes(d.name)?{linksPath:`links/${d.name}.json`}:{})});
     }
     init(divisionRoot,'https://github.com/fixture/division.git');
@@ -59,4 +60,5 @@
     put(divisionRoot,'division.json',JSON.stringify({namespace:'https://github.com/jamiemitchellconsultants/division-ontology#',stewards:['steward-one']},null,2)+'\n');
     put(divisionRoot,'sources.json',JSON.stringify({sources},null,2)+'\n');
+    if(linked) for(const name of LINKED_ORDERS) put(divisionRoot,`links/${name}.json`,JSON.stringify({source:`fixture/${name}`,links:[{local:`https://example.test/${name}/ontology#Order`,shared:'https://github.com/jamiemitchellconsultants/division-ontology#BusinessOrder',relation:'specializes'}]},null,2)+'\n');
     const mappings=[], bindings=[];
     for(const d of data) {
@@ -85,5 +87,5 @@
   const [action,directory,...extra]=process.argv.slice(2);
   const profile=extra.length===2 && extra[0]==='--profile' && action==='setup' ? extra[1] : undefined;
-  if(!['setup','teardown'].includes(action) || !directory || (extra.length && !profile)) { console.error('Usage: node test/fixtures/representative/setup.mjs setup /absolute/new-directory [--profile standard|demo]\n       node test/fixtures/representative/setup.mjs teardown /absolute/directory'); process.exitCode=1; }
+  if(!['setup','teardown'].includes(action) || !directory || (extra.length && !profile)) { console.error('Usage: node test/fixtures/representative/setup.mjs setup /absolute/new-directory [--profile standard|demo|linked]\n       node test/fixtures/representative/setup.mjs teardown /absolute/directory'); process.exitCode=1; }
   else try { if(!directory.startsWith('/')) throw new Error('Provide an absolute directory path'); if(action==='setup') { const f=await setup(directory,{profile}); console.log(`Synthetic fixture created at ${f.root}\nCatalog and registry commit: ${f.commit}\nSee fixture.json for checkout paths.`); } else { teardown(directory); console.log('Synthetic fixture removed.'); } } catch(error) { console.error(error.message); process.exitCode=1; }
 }
```

### Steps

- [ ] **Step 1:** Make the changes above. The Q1 test from Task 8 covers every profile, so it now covers `linked` too.
- [ ] **Step 2:** Run `node --test test/collected-graphs-nothing-lost.test.mjs test/snapshot-from-division.test.mjs test/representative-fixture.test.mjs`. Expected: PASS, with seven Q1 tests including `representative linked`.
- [ ] **Step 3:** Run `node --test test/impact-corpus.test.mjs`. Expected: PASS, which proves that `standard` is unchanged.
- [ ] **Step 4:** Review the staged diff, then commit `test: add linked representative sources` and push.

---

## Task 15: Six documented questions (B6, B7, B8, B16, Q2)

The tests read the queries from the guide, so the document is what is tested. Every query names the graph it reads from, so a statement is always attributed to its source.

`withoutNetwork` refuses sockets in this process and every transport in the git commands it starts. A second test proves that it does.

Queries 5 and 6 find linked terms with a filter. Do not rewrite them as a `UNION` with a `BIND`: `?shared` is not visible in that branch, and the query would also return Accounting (review focus 5).

### Files

#### 15.1 `test/source-graph-questions.test.mjs` (new)

````js
import test from 'node:test';
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import oxigraph from 'oxigraph';
import { runCli } from '../src/cli.mjs';
import { buildBundle } from '../src/workspace/bundle.mjs';
import { withoutNetwork } from './fixtures/isolated.mjs';
import { setup } from './fixtures/representative/setup.mjs';

const QUERIES = [...readFileSync(new URL('../docs/source-graphs.md', import.meta.url), 'utf8').matchAll(/```sparql\n([\s\S]*?)```/g)].map((match) => match[1]);
const KIT = 'https://ontology-kit.dev/schema#';
const sourceOf = (graph) => decodeURIComponent(graph.split(':')[3]).replace('fixture/', '');

function ask(divisionRoot) {
  const store = new oxigraph.Store();
  for (const name of ['combined.nq', 'graphs.nq']) store.load(readFileSync(join(divisionRoot, 'dist', name), 'utf8'), { format: 'application/n-quads' });
  return QUERIES.map((query) => store.query(query).map((row) => Object.fromEntries([...row].map(([name, value]) => [name, name === 'graph' ? sourceOf(value.value) : value.value]))));
}
const table = (rows, ...names) => rows.map((row) => names.map((name) => row[name])).sort();

function checkAnswers(answers) {
  assert.equal(answers.length, 6);
  const [talksTo, decisions, inferred, areas, denotes, claims] = answers;
  assert.deepEqual(table(talksTo, 'target', 'text'), [
    ['Email and SMS provider', '- The Checkout service sends customer messages through the Email and SMS provider.'],
    ['Order event publisher', '- The Checkout service writes order events to the outbox read by the Order event publisher.'],
    ['Orders database', '- The Checkout service writes payments to the Orders database.'],
    ['Payment gateway', '- The Checkout service calls the Payment gateway to authorise and capture cards.'],
  ]);
  assert.deepEqual(table(decisions, 'decision', 'target').map(([decision, target]) => [decision.slice(0, 8), target]),
    [['ADR 0001', 'Warehouse service'], ['ADR 0002', 'Warehouse service'], ['ADR 0003', 'Carrier integration adapter']]);
  assert.deepEqual(table(inferred, 'graph', 'from', 'to'), [
    ['accounting', 'Month-end close', 'Revenue recognition'],
    ['ecommerce', 'Refund handling', 'Accounting ledger'],
    ['ecommerce', 'Storefront API', 'Address lookup service'],
    ['warehouse', 'Returns receiving', 'Accounting'],
  ]);
  assert.ok(inferred.every((row) => row.text.includes(row.from)));
  assert.deepEqual(table(areas, 'graph', 'area', 'status'), [
    ['accounting', 'private/**', `${KIT}excluded`], ['accounting', 'src/accounting/legacy_vat/**', `${KIT}unknown`],
    ['ecommerce', 'private/**', `${KIT}excluded`], ['ecommerce', 'src/legacy/**', `${KIT}unknown`],
    ['warehouse', 'private/**', `${KIT}excluded`], ['warehouse', 'scripts/**', `${KIT}unknown`],
  ]);
  assert.deepEqual(table(denotes, 'graph', 'label'), [['ecommerce', 'Order processing'], ['warehouse', 'Order intake']]);
  assert.deepEqual(table(claims, 'graph', 'assertion').map(([graph, assertion]) => [graph, assertion.split('#')[1]]), [
    ['ecommerce', 'a-checkout-orchestration-to-component'], ['ecommerce', 'a-component-contains-order-placed-publisher'],
    ['ecommerce', 'a-component-contains-order-repository'], ['ecommerce', 'a-component-contains-order-service'],
    ['ecommerce', 'a-component-to-outbox-relay'], ['ecommerce', 'contains-container'],
    ['warehouse', 'a-container-contains-order-intake'], ['warehouse', 'a-order-intake-to-component'],
  ]);
  assert.equal(claims.find((row) => row.assertion.endsWith('#a-order-intake-to-component')).text, '- Order intake hands each new fulfilment order to Fulfilment processing.');
}

test('B6, B7, B8, B16, Q2: the documented queries answer from a clone alone, and still do after Warehouse is retired and deleted', async () => {
  const directory = mkdtempSync(join(tmpdir(), 'source-graph-questions-'));
  try {
    const { divisionRoot, checkouts } = await setup(join(directory, 'linked'), { profile: 'linked' });
    const answers = await withoutNetwork(() => ask(divisionRoot));
    checkAnswers(answers);

    const manifest = join(divisionRoot, 'sources.json');
    writeFileSync(manifest, JSON.stringify({ ...JSON.parse(readFileSync(manifest, 'utf8')), retired: ['fixture/warehouse'] }));
    rmSync(checkouts.get('fixture/warehouse'), { recursive: true });
    const flags = [...checkouts].filter(([id]) => id !== 'fixture/warehouse').flatMap(([id, path]) => ['--checkout', `${id}=${path}`]);
    await withoutNetwork(async () => {
      for (const command of ['build', 'check']) await runCli([command, ...flags], { root: divisionRoot });
    });
    const git = (...args) => execFileSync('git', args, { cwd: divisionRoot, encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] }).trim();
    git('commit', '-qam', 'Retire Warehouse');
    for (const checkout of checkouts.values()) rmSync(checkout, { recursive: true, force: true });
    await withoutNetwork(() => {
      assert.deepEqual(ask(divisionRoot), answers);
      const commit = git('rev-parse', 'HEAD'), bundle = buildBundle({ divisionRoot, catalogCommit: commit, registryCommit: commit });
      assert.ok(bundle.manifest.sources.every((source) => source.graphStatus === 'available'));
    });
  } finally { rmSync(directory, { recursive: true, force: true }); }
});

test('Q2: the isolation used above refuses a clone and a connection', async () => {
  await withoutNetwork(async () => {
    assert.throws(() => execFileSync('git', ['ls-remote', 'https://example.invalid/x.git'], { stdio: 'pipe' }), /not allowed|protocol/i);
    await assert.rejects(fetch('https://example.invalid/'));
  });
});
````

#### 15.2 `docs/source-graphs.md`

````diff
--- a/docs/source-graphs.md
+++ b/docs/source-graphs.md
@@ -11,5 +11,5 @@
 | `dist/catalog.json`, `dist/catalog.md` | Every source with its commit, its state and the status of its graph. |

-Load both `.nq` files into any SPARQL 1.1 tool.
+Load both `.nq` files into any SPARQL 1.1 tool. The queries below run as they are.

 ## Which graph a statement is in
@@ -71,2 +71,97 @@

 Merge the template change, let one catalog sync run and merge, then publish a workspace snapshot from the commit it produces. Until then the running workspace keeps its current snapshot.
+
+## Queries
+
+The source names and labels are those of the linked test division. Replace them with your own.
+
+### 1. What does a component communicate with, and what text supports each claim?
+
+```sparql
+PREFIX kit: <https://ontology-kit.dev/schema#>
+PREFIX rdfs: <http://www.w3.org/2000/01/rdf-schema#>
+PREFIX division: <urn:division-ontology:term:>
+SELECT ?target ?path ?text WHERE {
+  GRAPH ?graph {
+    ?assertion kit:subject/rdfs:label "Checkout service" ; kit:relationship kit:communicates-with ;
+      kit:object/rdfs:label ?target ; kit:evidence ?evidence .
+    ?evidence kit:path ?path .
+  }
+  FILTER(STRSTARTS(STR(?graph), "urn:division-ontology:source-graph:fixture%2Fecommerce:"))
+  BIND(IRI(REPLACE(STR(?graph), ":source-graph:", ":cited:")) AS ?cited)
+  GRAPH ?cited { ?evidence division:citedText ?text }
+} ORDER BY ?target
+```
+
+### 2. Which decisions are accepted, and what do they apply to?
+
+```sparql
+PREFIX kit: <https://ontology-kit.dev/schema#>
+PREFIX rdfs: <http://www.w3.org/2000/01/rdf-schema#>
+SELECT ?decision ?target WHERE {
+  GRAPH ?graph {
+    ?node kit:kind kit:decision ; kit:designStatus kit:accepted ; rdfs:label ?decision .
+    ?assertion kit:subject ?node ; kit:relationship <https://example.test/architecture#applies-to> ;
+      kit:object/rdfs:label ?target .
+  }
+  FILTER(STRSTARTS(STR(?graph), "urn:division-ontology:source-graph:fixture%2Fwarehouse:"))
+} ORDER BY ?decision
+```
+
+### 3. Which claims are inferred, and on what evidence?
+
+```sparql
+PREFIX kit: <https://ontology-kit.dev/schema#>
+PREFIX rdfs: <http://www.w3.org/2000/01/rdf-schema#>
+PREFIX division: <urn:division-ontology:term:>
+SELECT ?graph ?from ?to ?text WHERE {
+  GRAPH ?graph {
+    ?assertion kit:basis kit:inferred ; kit:subject/rdfs:label ?from ; kit:object/rdfs:label ?to ; kit:evidence ?evidence .
+  }
+  BIND(IRI(REPLACE(STR(?graph), ":source-graph:", ":cited:")) AS ?cited)
+  GRAPH ?cited { ?evidence division:citedText ?text }
+} ORDER BY ?graph ?from
+```
+
+### 4. Which areas does each source mark as unknown or excluded?
+
+```sparql
+PREFIX kit: <https://ontology-kit.dev/schema#>
+SELECT ?graph ?area ?status WHERE {
+  GRAPH ?graph { ?coverage kit:pathSelector ?area ; kit:status ?status }
+  FILTER(?status IN (kit:unknown, kit:excluded))
+} ORDER BY ?graph ?area
+```
+
+### 5. Which sources have something that denotes a shared term, or a term linked to it?
+
+```sparql
+PREFIX kit: <https://ontology-kit.dev/schema#>
+PREFIX owl: <http://www.w3.org/2002/07/owl#>
+PREFIX rdfs: <http://www.w3.org/2000/01/rdf-schema#>
+SELECT ?graph ?node ?label WHERE {
+  GRAPH <urn:division-ontology:core> { ?shared rdfs:label "BusinessOrder" }
+  GRAPH ?graph { ?node kit:denotes ?term ; rdfs:label ?label }
+  FILTER(?term = ?shared || EXISTS { GRAPH <urn:division-ontology:links> { ?term owl:equivalentClass|rdfs:subClassOf ?shared } })
+} ORDER BY ?graph
+```
+
+### 6. What does each of those sources claim about those things, with the supporting text?
+
+```sparql
+PREFIX kit: <https://ontology-kit.dev/schema#>
+PREFIX owl: <http://www.w3.org/2002/07/owl#>
+PREFIX rdfs: <http://www.w3.org/2000/01/rdf-schema#>
+PREFIX division: <urn:division-ontology:term:>
+SELECT DISTINCT ?graph ?assertion ?from ?relationship ?to ?text WHERE {
+  GRAPH <urn:division-ontology:core> { ?shared rdfs:label "BusinessOrder" }
+  GRAPH ?graph {
+    ?node kit:denotes ?term .
+    ?assertion kit:subject|kit:object ?node ; kit:subject/rdfs:label ?from ; kit:relationship ?relationship ;
+      kit:object/rdfs:label ?to ; kit:evidence ?evidence .
+  }
+  FILTER(?term = ?shared || EXISTS { GRAPH <urn:division-ontology:links> { ?term owl:equivalentClass|rdfs:subClassOf ?shared } })
+  BIND(IRI(REPLACE(STR(?graph), ":source-graph:", ":cited:")) AS ?cited)
+  GRAPH ?cited { ?evidence division:citedText ?text }
+} ORDER BY ?graph ?assertion
+```
````

#### 15.3 `package.json`

```diff
--- a/package.json
+++ b/package.json
@@ -32,4 +32,5 @@
   "devDependencies": {
     "@axe-core/playwright": "4.10.2",
+    "oxigraph": "0.5.14",
     "playwright": "1.63.0",
     "yaml": "2.8.1"
```

### Steps

- [ ] **Step 1:** Install the engine. Expected: `package.json` gains `"oxigraph": "0.5.14"` under `devDependencies`, and the lock file changes for that package only.

  ```bash
  npm install --ignore-scripts --save-dev --save-exact oxigraph@0.5.14
  ```

- [ ] **Step 2:** Write the test file. Run `node --test test/source-graph-questions.test.mjs`. Expected: FAIL, because the guide has no queries.
- [ ] **Step 3:** Add the queries to the guide. Run the test again. Expected: PASS.
- [ ] **Step 4:** Review the staged diff, then commit `docs: answer six questions about source graphs from a clone` and push.

---

**I4 boundary.** This is the last increment. Run `npm test` once, then `node --test test/acceptance/c4.test.mjs test/acceptance/onboarding.test.mjs test/acceptance/relationships.test.mjs test/acceptance/usage-projection.test.mjs`, and fix anything that fails. Tick the build criteria, and open the build pull request with a body that starts `Closes #483` and also closes #477. Post the handoff to the user. Then stop.
