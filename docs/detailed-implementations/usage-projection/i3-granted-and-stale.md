# I3. Granted sources, withdrawal and stale carry: detailed implementation plan

**Inputs:**
- [Behaviours](../../features/usage-projection/02-behaviours.md). Delivered here: B13, B14, B22 and B23. Quality attributes respected: Q1, Q3 and Q6.
- [Architecture](../../features/usage-projection/03-architecture.md). ADRs [0061](../../adr/0061-record-usage-consent-in-sources-json-or-a-granted-sources-own-file.md) and [0062](../../adr/0062-project-usage-from-each-open-checkout-with-the-c4-graph-loader.md).
- [Task overview](../../superpowers/plans/usage-projection/plan.md): read its Global constraints first.
- [I2](i2-registered-usage.md) is done: registered sources publish usage, and `projectSourceUsage` maps every graph outcome to a status.

**Branch:** `feature/usage-projection/dev-build`. **Start:** the I2 handoff is posted on #441 and CI is green.

**Every task:**
1. Write the test file shown, and run it with `node --test <file>` to see it fail.
2. Write the code, and run `npm test` to see everything pass. Where `dotnet` is not installed, run `node --test test/*.test.mjs` instead; only the C4 and impact tests that need the .NET engine may fail, and they fail the same way on `main`.
3. Review the staged diff with `git diff --cached` and `git diff --cached --check`.
4. Commit with the message given, then push.

Never stage `dist/`. A `diff` block shows the change to an existing file: apply the lines marked `+` and `-` where the unchanged lines around them show.

What is deployable at the end: the whole feature. Granted owners opt in and out with `.division-usage.json`, stale granted sources keep their last published usage, and every status can be told apart.

---

## Task 10: Granted consent file (B13, review focus 3)

`.division-usage.json` is read from the verified checkout at the commit being imported, with the same file rules as `.division-ontology.json`: a regular file of at most 16 KiB. Exactly `{ "schemaVersion": 1, "publishUsage": <boolean> }` is valid, in either key order. A missing file or `false` is `consent-absent`; anything else is `consent-invalid`. `importOne` reads consent and projects usage only after the import has succeeded, and adds the Usage to the outcome as `usage`; the import `result` is never changed by it, so a malformed consent file cannot make a granted source invalid (ADR 0061). `parseImportConfiguration` and the import status rows do not change.

### 10.1 `test/usage-granted-consent.test.mjs`

```js
import test from 'node:test';
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { symlinkSync } from 'node:fs';
import { join } from 'node:path';
import { GRANTED_CONSENT_PATH, parseGrantedConsent, readGrantedConsent } from '../src/usage.mjs';
import { createGraphSource } from './fixtures/usage/source-graph.mjs';

const git = (args, cwd) => execFileSync('git', args, { cwd, encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] });
const absent = { ok: false, reason: 'consent-absent' };
const invalid = { ok: false, reason: 'consent-invalid' };

test('ADR 0061: parseGrantedConsent accepts exactly schemaVersion 1 and a boolean publishUsage', () => {
  assert.deepEqual(parseGrantedConsent('{"schemaVersion":1,"publishUsage":true}'), { ok: true });
  assert.deepEqual(parseGrantedConsent('{"publishUsage":true,"schemaVersion":1}'), { ok: true });
  assert.deepEqual(parseGrantedConsent('{"schemaVersion":1,"publishUsage":false}'), absent);
  assert.deepEqual(parseGrantedConsent(null), absent);
  for (const text of ['', 'not json', '[]', 'null', 'true', '{"schemaVersion":1}', '{"publishUsage":true}',
    '{"schemaVersion":2,"publishUsage":true}', '{"schemaVersion":"1","publishUsage":true}', '{"schemaVersion":1,"publishUsage":"true"}',
    '{"schemaVersion":1,"publishUsage":true,"division":"x"}']) {
    assert.deepEqual(parseGrantedConsent(text), invalid, text);
  }
});

function consentOf(files, prepare) {
  const source = createGraphSource(files);
  try {
    let commit = source.commit;
    if (prepare) commit = prepare(source.dir);
    return readGrantedConsent({ checkout: source.dir, commit, git });
  } finally { source.cleanup(); }
}

test('readGrantedConsent reads the file at the commit', () => {
  assert.deepEqual(consentOf({ [GRANTED_CONSENT_PATH]: '{"schemaVersion":1,"publishUsage":true}\n' }), { ok: true });
  assert.deepEqual(consentOf({ 'README.md': 'no consent\n' }), absent);
});

test('readGrantedConsent refuses a file over 16 KiB, a directory and a symbolic link', () => {
  const big = JSON.stringify({ schemaVersion: 1, publishUsage: true }) + ' '.repeat(16384);
  assert.deepEqual(consentOf({ [GRANTED_CONSENT_PATH]: big }), invalid);
  assert.deepEqual(consentOf({ [`${GRANTED_CONSENT_PATH}/inner.json`]: '{}' }), invalid);
  const linked = consentOf({ 'target.json': '{"schemaVersion":1,"publishUsage":true}' }, (dir) => {
    symlinkSync('target.json', join(dir, GRANTED_CONSENT_PATH));
    git(['add', '-A'], dir);
    git(['-c', 'user.name=Test', '-c', 'user.email=test@example.invalid', 'commit', '-q', '-m', 'link'], dir);
    return git(['rev-parse', 'HEAD'], dir).trim();
  });
  assert.deepEqual(linked, invalid);
});

test('review focus 3: a malformed consent file leaves the granted import unchanged and only its usage not published', async () => {
  const { createFixtureDivision } = await import('./fixtures/onboarding/fixture-division.mjs');
  const { importGrantedSources } = await import('../src/granted-sources.mjs');
  const { usageGraphFiles } = await import('./fixtures/usage/source-graph.mjs');
  const division = createFixtureDivision();
  try {
    division.addSource('example/granted');
    division.commitSource('example/granted', { ...usageGraphFiles(), [GRANTED_CONSENT_PATH]: '{"schemaVersion":1,"publishUsage":"yes"}' });
    const importOf = () => importGrantedSources({ repositories: [{ id: 'example/granted', defaultBranch: 'main', hasConfig: true }], published: new Map(), urlFor: division.urlFor })[0];
    const malformed = importOf();
    assert.equal(malformed.result.ok, true);
    assert.deepEqual(malformed.usage, { status: 'not-published', reason: 'consent-invalid', leftOut: null, nodes: [], records: [] });
    division.commitSource('example/granted', { [GRANTED_CONSENT_PATH]: '{"schemaVersion":1,"publishUsage":true}' });
    const consented = importOf();
    assert.equal(consented.result.ok, true);
    assert.equal(consented.usage.status, 'available');
    assert.equal(consented.result.quads.length, malformed.result.quads.length, 'consent never changes the imported ontology');
  } finally { division.cleanup(); }
});
```

### 10.2 `src/usage.mjs`

```diff
--- a/src/usage.mjs
+++ b/src/usage.mjs
@@ -1,8 +1,13 @@
-// Usage projection for one source (feature #441, ADRs 0061 and 0062).
+// Usage projection for one source (feature #441, ADRs 0061 and 0062): consent, projection from the source graph, and stale carry.
 import { coverageFor, loadSourceGraph } from './c4/graph.mjs';
 import { readAtCommit } from './c4/git.mjs';
 import { InfrastructureError } from './errors.mjs';
-import { KIT, USAGE_KINDS, notPublished } from './usage-format.mjs';
+import { KIT, USAGE_KINDS, USAGE_SCHEMA_VERSION, notPublished } from './usage-format.mjs';
+
+/** The granted source's consent file, at its repository root (ADR 0061). */
+export const GRANTED_CONSENT_PATH = '.division-usage.json';
+/** The largest granted consent file read, in bytes: the same limit as .division-ontology.json. */
+export const GRANTED_CONSENT_MAX_BYTES = 16384;

 const DECISION = KIT + 'decision';
 const usageKinds = new Set(USAGE_KINDS);
@@ -17,6 +22,37 @@
   return source?.publishUsage === true ? { ok: true } : { ok: false, reason: 'consent-absent' };
 }

+/**
+ * Parses a granted source's .division-usage.json text.
+ * @param {string|null} text The file text, or null when the file does not exist.
+ * @returns {{ok: true} | {ok: false, reason: 'consent-absent'|'consent-invalid'}} The consent.
+ */
+export function parseGrantedConsent(text) {
+  if (text === null) return { ok: false, reason: 'consent-absent' };
+  let value;
+  try { value = JSON.parse(text); } catch { return { ok: false, reason: 'consent-invalid' }; }
+  const valid = value !== null && typeof value === 'object' && !Array.isArray(value)
+    && Object.keys(value).length === 2 && value.schemaVersion === USAGE_SCHEMA_VERSION && typeof value.publishUsage === 'boolean';
+  if (!valid) return { ok: false, reason: 'consent-invalid' };
+  return value.publishUsage ? { ok: true } : { ok: false, reason: 'consent-absent' };
+}
+
+/**
+ * Reads a granted source's consent from its verified checkout at the imported commit.
+ * @param {{checkout: string, commit: string, git: (args: string[], cwd: string) => string}} input The checkout,
+ *   the commit and a git runner that throws on failure.
+ * @returns {{ok: true} | {ok: false, reason: 'consent-absent'|'consent-invalid'}} The consent.
+ * @throws {Error} When git fails; the caller treats that as an infrastructure failure.
+ */
+export function readGrantedConsent({ checkout, commit, git }) {
+  const listing = git(['ls-tree', commit, '--', GRANTED_CONSENT_PATH], checkout).trimEnd();
+  if (!listing) return parseGrantedConsent(null);
+  const match = /^([0-9]{6}) blob ([0-9a-f]+)\t/.exec(listing);
+  if (!match || !['100644', '100755'].includes(match[1])) return { ok: false, reason: 'consent-invalid' };
+  if (Number(git(['cat-file', '-s', match[2]], checkout)) > GRANTED_CONSENT_MAX_BYTES) return { ok: false, reason: 'consent-invalid' };
+  return parseGrantedConsent(git(['show', `${commit}:${GRANTED_CONSENT_PATH}`], checkout));
+}
+
 const isInfrastructure = (error) => error instanceof InfrastructureError
   || (error && typeof error === 'object' && 'status' in error && 'stderr' in error)
   || GIT_COMMIT_FAILURE.test(error?.message ?? '');
```

### 10.3 `src/granted-sources.mjs`

```diff
--- a/src/granted-sources.mjs
+++ b/src/granted-sources.mjs
@@ -4,6 +4,7 @@
 import { REASON_CODES, reason } from './import-status.mjs';
 import { readSourceOntology } from './rdf.mjs';
 import { resolveSource } from './sources.mjs';
+import { projectSourceUsage, readGrantedConsent } from './usage.mjs';

 const git = (args, cwd) => execFileSync('git', args, { cwd, encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] });
 const byCodepoint = (a, b) => a < b ? -1 : a > b ? 1 : 0;
@@ -28,7 +29,7 @@
   return null;
 }

-function importOne(repository, urlFor, checkoutOverrides) {
+function importOne(repository, urlFor, checkoutOverrides, log) {
   const { id, defaultBranch } = repository;
   let resolved;
   try { resolved = resolveSource({ id, url: urlFor(id), ref: defaultBranch }, checkoutOverrides); }
@@ -42,7 +43,10 @@
       const quads = readSourceOntology({ id, ontologyPath, namespace }, directory, commit);
       const foreign = foreignSubject(quads, namespace);
       if (foreign) return { id, attemptedCommit: commit, result: { ok: false, reason: reason('concept-outside-namespace', foreign) } };
-      return { id, attemptedCommit: commit, result: { ok: true, namespace, quads } };
+      // Usage is read while the checkout is open; it never changes the import result (ADRs 0061, 0062).
+      const consent = readGrantedConsent({ checkout: directory, commit, git });
+      const usage = projectSourceUsage({ checkout: directory, commit, consent, log: (line) => log(`${id}: ${line}`) });
+      return { id, attemptedCommit: commit, result: { ok: true, namespace, quads }, usage };
     } catch (error) {
       if (!REASON_CODES.includes(error.code)) throw error;
       return { id, attemptedCommit: commit, result: { ok: false, reason: reason(error.code, error.detail) } };
@@ -53,9 +57,9 @@
   } finally { resolved.cleanup(); }
 }

-export function importGrantedSources({ repositories, published, urlFor = (id) => `https://github.com/${id}.git`, checkoutOverrides = new Map() }) {
+export function importGrantedSources({ repositories, published, urlFor = (id) => `https://github.com/${id}.git`, checkoutOverrides = new Map(), log = () => {} }) {
   return [...repositories]
     .sort((a, b) => byCodepoint(a.id, b.id))
     .filter((repository) => repository.hasConfig || published.has(repository.id))
-    .map((repository) => importOne(repository, urlFor, checkoutOverrides));
+    .map((repository) => importOne(repository, urlFor, checkoutOverrides, log));
 }
```

Commit: `feat: read granted sources' usage consent`

---

## Task 11: Granted usage in the build, and withdrawal (B11, B13, B14)

The build passes its log writer to `importGrantedSources` and uses each current granted source's imported Usage. A source the catalog carries as stale is still listed `not-published` here; Task 12 carries its usage.

### 11.1 `test/usage-granted.test.mjs`

```js
import test from 'node:test';
import assert from 'node:assert/strict';
import { createFixtureDivision } from './fixtures/onboarding/fixture-division.mjs';
import { usageGraphFiles } from './fixtures/usage/source-graph.mjs';
import { GRANTED_CONSENT_PATH } from '../src/usage.mjs';
import { validateProjection } from '../src/usage-format.mjs';

const ID = 'example/granted';
const consent = (publishUsage) => ({ [GRANTED_CONSENT_PATH]: `${JSON.stringify({ schemaVersion: 1, publishUsage })}\n` });
const quiet = { log: () => {} };
const entryOf = (division) => JSON.parse(division.dist('usage.json')).sources.find((s) => s.id === ID);

function grantedDivision(files) {
  const division = createFixtureDivision();
  division.addSource(ID);
  division.commitSource(ID, files);
  division.grant(ID);
  return division;
}

test('B13: a granted owner opts in with .division-usage.json, without any change to the division', async () => {
  const division = grantedDivision({ ...usageGraphFiles(), ...consent(true) });
  try {
    await division.run('build', quiet);
    const entry = entryOf(division);
    assert.deepEqual(validateProjection(JSON.parse(division.dist('usage.json'))), []);
    assert.deepEqual({ origin: entry.origin, url: entry.url, stale: entry.stale, status: entry.status },
      { origin: 'granted', url: `https://github.com/${ID}`, stale: false, status: 'available' });
    assert.equal(entry.records.length, 5);
    assert.equal(entry.commit, division.head(ID));
    assert.equal(division.catalog().importStatus.find((row) => row.source === ID).status, 'current');
  } finally { division.cleanup(); }
});

test('B11: a granted source without the consent file is not published', async () => {
  const division = grantedDivision(usageGraphFiles());
  try {
    await division.run('build', quiet);
    assert.deepEqual({ status: entryOf(division).status, reason: entryOf(division).reason }, { status: 'not-published', reason: 'consent-absent' });
  } finally { division.cleanup(); }
});

test('B14: withdrawing consent removes the records from the next projection', async () => {
  const division = grantedDivision({ ...usageGraphFiles(), ...consent(true) });
  try {
    await division.run('build', quiet);
    assert.equal(entryOf(division).status, 'available');
    division.commitSource(ID, consent(false));
    await division.run('build', quiet);
    assert.deepEqual({ status: entryOf(division).status, reason: entryOf(division).reason, records: entryOf(division).records },
      { status: 'not-published', reason: 'consent-absent', records: [] });
    division.commitSource(ID, { [GRANTED_CONSENT_PATH]: null });
    await division.run('build', quiet);
    assert.equal(entryOf(division).status, 'not-published');
    await division.run('check', quiet);
  } finally { division.cleanup(); }
});
```

### 11.2 `src/cli.mjs`

```diff
--- a/src/cli.mjs
+++ b/src/cli.mjs
@@ -93,11 +93,14 @@
     } finally { resolved.cleanup(); }
   }
   const reservedNamespaces = new Map([[namespace, 'division core'], ...configuredSources.map((source) => [source.namespace, source.id])]);
-  const outcomes = importGrantedSources({ repositories: discovery.repositories, published, urlFor: options.urlFor, checkoutOverrides: overrides });
+  const outcomes = importGrantedSources({ repositories: discovery.repositories, published, urlFor: options.urlFor, checkoutOverrides: overrides, log });
   const granted = classifyGrantedSources({ discovery, outcomes, published, registeredIds, reservedNamespaces });
   const { catalog, quads } = buildCatalog({ coreQuads, sources: [...sources, ...granted.sources], links, coreNamespace: namespace, importStatus: granted.rows });
+  const importedUsage = new Map(outcomes.map((outcome) => [outcome.id, outcome.usage]));
   for (const source of granted.sources) {
-    usageEntries.push({ id: source.id, origin: 'granted', url: `https://github.com/${source.id}`, commit: source.commit, stale: source.stale, usage: notPublished() });
+    // Task 12 carries stale sources' usage from the committed projection.
+    const usage = source.stale ? notPublished() : importedUsage.get(source.id);
+    usageEntries.push({ id: source.id, origin: 'granted', url: `https://github.com/${source.id}`, commit: source.commit, stale: source.stale, usage });
   }
   const outputs = await renderOutputs(catalog, quads);
   outputs[USAGE_FILE] = renderUsage({ namespace, catalogJson: outputs['catalog.json'], sources: usageEntries });
```

Commit: `feat: publish granted sources' usage`

---

## Task 12: Stale carry and distinguishable statuses (B22, B23)

Like the catalog, the build reads the committed `dist/usage.json` as an input. A granted source the catalog carries as stale gets its previous entry's status, reason, counts, nodes and records unchanged, with `stale: true`, when the previous entry's commit equals the carried commit. Otherwise it is `unavailable` with `source-not-readable`. A missing, unreadable or other-version committed projection counts as having no previous entries, so the first build after the feature needs no migration (ADR 0062 rule 6). `verifyRefresh` already copies the base `dist/` into its build root, so a trusted fresh build reproduces carried usage; the tests show it through `check`.

### 12.1 `test/usage-stale.test.mjs`

```js
import test from 'node:test';
import assert from 'node:assert/strict';
import { mkdirSync, rmSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { createFixtureDivision } from './fixtures/onboarding/fixture-division.mjs';
import { KIT, usageGraphFiles } from './fixtures/usage/source-graph.mjs';
import { GRANTED_CONSENT_PATH, carryStaleUsage, readPublishedUsage } from '../src/usage.mjs';
import { validateProjection } from '../src/usage-format.mjs';

const ID = 'example/granted';
const quiet = { log: () => {} };
const consented = { ...usageGraphFiles(), [GRANTED_CONSENT_PATH]: '{"schemaVersion":1,"publishUsage":true}\n' };
const entryOf = (division, id = ID) => JSON.parse(division.dist('usage.json')).sources.find((s) => s.id === id);
const withoutStale = ({ stale, ...rest }) => rest;

async function publishedDivision() {
  const division = createFixtureDivision();
  division.addSource(ID);
  division.commitSource(ID, consented);
  division.grant(ID);
  await division.run('build', quiet);
  return division;
}

test('carryStaleUsage copies the previous entry only when its commit matches', () => {
  const usage = { status: 'available', reason: null, leftOut: { inferred: 0, noUsageKind: 0, noCoveredEvidence: 0 }, nodes: [], records: [] };
  const previous = new Map([[ID, { id: ID, commit: 'a'.repeat(40), stale: false, ...usage }]]);
  assert.deepEqual(carryStaleUsage(previous, ID, 'a'.repeat(40)), usage);
  const unreadable = { status: 'unavailable', reason: 'source-not-readable', leftOut: null, nodes: [], records: [] };
  assert.deepEqual(carryStaleUsage(previous, ID, 'b'.repeat(40)), unreadable);
  assert.deepEqual(carryStaleUsage(new Map(), ID, 'a'.repeat(40)), unreadable);
});

test('readPublishedUsage treats a missing, unreadable or other-version projection as empty', () => {
  const division = createFixtureDivision();
  try {
    const path = join(division.root, 'dist', 'usage.json');
    assert.equal(readPublishedUsage(division.root).size, 0);
    mkdirSync(join(division.root, 'dist'), { recursive: true });
    for (const text of ['{ broken', '{"schemaVersion":2,"sources":[]}', '{"schemaVersion":1}']) {
      writeFileSync(path, text);
      assert.equal(readPublishedUsage(division.root).size, 0, text);
    }
    writeFileSync(path, JSON.stringify({ schemaVersion: 1, sources: [{ id: ID, commit: 'a'.repeat(40) }] }));
    assert.equal(readPublishedUsage(division.root).get(ID).commit, 'a'.repeat(40));
  } finally { division.cleanup(); }
});

test('B22: a granted source whose access was removed is carried stale with its records unchanged', async () => {
  const division = await publishedDivision();
  try {
    const before = entryOf(division);
    division.revoke(ID);
    await division.run('build', quiet);
    const after = entryOf(division);
    assert.equal(after.stale, true);
    assert.deepEqual(withoutStale(after), withoutStale(before));
    await division.run('check', quiet);
  } finally { division.cleanup(); }
});

test('B22: a granted source whose import fails is carried at its published commit', async () => {
  const division = await publishedDivision();
  try {
    const before = entryOf(division);
    division.commitSource(ID, { '.division-ontology.json': '{ broken' });
    await division.run('build', quiet);
    const after = entryOf(division);
    assert.equal(after.stale, true);
    assert.equal(after.commit, before.commit);
    assert.deepEqual(after.records, before.records);
  } finally { division.cleanup(); }
});

test('B22: without a previous entry for the carried commit the source is unavailable and not readable', async () => {
  const division = await publishedDivision();
  try {
    rmSync(join(division.root, 'dist', 'usage.json'));
    division.revoke(ID);
    await division.run('build', quiet);
    const after = entryOf(division);
    assert.deepEqual({ stale: after.stale, status: after.status, reason: after.reason, records: after.records },
      { stale: true, status: 'unavailable', reason: 'source-not-readable', records: [] });
  } finally { division.cleanup(); }
});

test('B23: every status is distinguishable in one projection', async () => {
  const division = await publishedDivision();
  try {
    const emptyGraph = {
      'ontology.config.json': JSON.stringify({ sourceGraph: { enabled: true, root: 'graph', evidence: {} } }),
      'graph/graph.ttl': `@prefix kit: <${KIT}> . <urn:g:manifest> a kit:SourceKnowledgeGraph ; kit:schemaVersion 2 .\n`,
    };
    const registered = {
      'example/not-published': [{}, usageGraphFiles()],
      'example/not-enabled': [{ publishUsage: true }, { 'ontology.config.json': '{"sourceGraph":{"enabled":false}}' }],
      'example/invalid': [{ publishUsage: true }, usageGraphFiles({ uncoveredEvidence: true })],
      'example/no-records': [{ publishUsage: true }, emptyGraph],
    };
    for (const [id, [extra, files]] of Object.entries(registered)) {
      division.addSource(id);
      division.commitSource(id, files);
      division.register(id, extra);
    }
    division.revoke(ID);
    await division.run('build', quiet);
    const projection = JSON.parse(division.dist('usage.json'));
    assert.deepEqual(validateProjection(projection), []);
    const summary = Object.fromEntries(projection.sources.map((s) => [s.id, [s.status, s.reason, s.stale, s.records.length > 0]]));
    assert.deepEqual(summary, {
      'example/granted': ['available', null, true, true],
      'example/invalid': ['invalid', 'graph-invalid', false, false],
      'example/no-records': ['available', null, false, false],
      'example/not-enabled': ['unavailable', 'graph-not-enabled', false, false],
      'example/not-published': ['not-published', 'consent-absent', false, false],
    });
  } finally { division.cleanup(); }
});
```

### 12.2 `src/usage.mjs`

```diff
--- a/src/usage.mjs
+++ b/src/usage.mjs
@@ -1,8 +1,10 @@
 // Usage projection for one source (feature #441, ADRs 0061 and 0062): consent, projection from the source graph, and stale carry.
+import { existsSync, readFileSync } from 'node:fs';
+import { join } from 'node:path';
 import { coverageFor, loadSourceGraph } from './c4/graph.mjs';
 import { readAtCommit } from './c4/git.mjs';
 import { InfrastructureError } from './errors.mjs';
-import { KIT, USAGE_KINDS, USAGE_SCHEMA_VERSION, notPublished } from './usage-format.mjs';
+import { KIT, USAGE_FILE, USAGE_KINDS, USAGE_SCHEMA_VERSION, notPublished } from './usage-format.mjs';

 /** The granted source's consent file, at its repository root (ADR 0061). */
 export const GRANTED_CONSENT_PATH = '.division-usage.json';
@@ -128,3 +130,31 @@
   });
   return { status: 'available', reason: null, leftOut, nodes, records };
 }
+
+/**
+ * Reads the committed projection's source entries, the build input for stale carry (ADR 0062, rule 6).
+ * @param {string} root The division repository root.
+ * @returns {Map<string, object>} Source entries by id; empty when the file is missing, unreadable or another version.
+ */
+export function readPublishedUsage(root) {
+  const path = join(root, 'dist', USAGE_FILE);
+  if (!existsSync(path)) return new Map();
+  try {
+    const value = JSON.parse(readFileSync(path, 'utf8'));
+    if (value?.schemaVersion !== USAGE_SCHEMA_VERSION || !Array.isArray(value.sources)) return new Map();
+    return new Map(value.sources.map((source) => [source.id, source]));
+  } catch { return new Map(); }
+}
+
+/**
+ * The usage of a granted source the catalog carries as stale.
+ * @param {Map<string, object>} previous The committed projection's entries, from readPublishedUsage.
+ * @param {string} id The source id.
+ * @param {string} commit The carried commit.
+ * @returns {object} The previous Usage unchanged when its commit matches, otherwise unavailable with source-not-readable.
+ */
+export function carryStaleUsage(previous, id, commit) {
+  const entry = previous.get(id);
+  if (!entry || entry.commit !== commit) return unavailable('source-not-readable');
+  return { status: entry.status, reason: entry.reason, leftOut: entry.leftOut, nodes: entry.nodes, records: entry.records };
+}
```

### 12.3 `src/cli.mjs`

```diff
--- a/src/cli.mjs
+++ b/src/cli.mjs
@@ -13,8 +13,8 @@
 import { importGrantedSources } from './granted-sources.mjs';
 import { checkRelationships, formatProblem } from './relationships.mjs';
 import { readAtCommit } from './c4/git.mjs';
-import { USAGE_FILE, notPublished, renderUsage } from './usage-format.mjs';
-import { projectSourceUsage, registeredConsent } from './usage.mjs';
+import { USAGE_FILE, renderUsage } from './usage-format.mjs';
+import { carryStaleUsage, projectSourceUsage, readPublishedUsage, registeredConsent } from './usage.mjs';

 const relationshipsUsage = 'usage: node src/cli.mjs relationships check [--base <ref>]';

@@ -67,6 +67,7 @@
   const configuredSources = loadSources(join(root, 'sources.json'));
   const registeredIds = new Set(configuredSources.map((source) => source.id));
   const published = readPublishedState(root);
+  const publishedUsage = readPublishedUsage(root);
   const log = options.log ?? ((line) => console.error(`division ontology: ${line}`));
   const grantProvider = 'grantProvider' in options ? options.grantProvider : defaultProvider(env);
   if (!grantProvider && [...published.keys()].some((id) => !registeredIds.has(id))) {
@@ -98,8 +99,7 @@
   const { catalog, quads } = buildCatalog({ coreQuads, sources: [...sources, ...granted.sources], links, coreNamespace: namespace, importStatus: granted.rows });
   const importedUsage = new Map(outcomes.map((outcome) => [outcome.id, outcome.usage]));
   for (const source of granted.sources) {
-    // Task 12 carries stale sources' usage from the committed projection.
-    const usage = source.stale ? notPublished() : importedUsage.get(source.id);
+    const usage = source.stale ? carryStaleUsage(publishedUsage, source.id, source.commit) : importedUsage.get(source.id);
     usageEntries.push({ id: source.id, origin: 'granted', url: `https://github.com/${source.id}`, commit: source.commit, stale: source.stale, usage });
   }
   const outputs = await renderOutputs(catalog, quads);
```

Commit: `feat: carry stale granted sources' usage`

---

## Task 13: Build cost on a reference-size graph, and granted documentation (Q1, B13, B14)

Q1 allows at most 60 seconds of extra build time for a source of the reference size, 10,000 nodes and 50,000 assertions. The test generates such a graph in one 8.7 MB Turtle file over 100 evidence files and times the projector and the projection's rendering, which are the build's only new work. It takes about 15 seconds on a small cloud container, fixture creation included.

### 13.1 `test/fixtures/usage/source-graph.mjs`

```diff
--- a/test/fixtures/usage/source-graph.mjs
+++ b/test/fixtures/usage/source-graph.mjs
@@ -117,3 +117,31 @@
   git(dir, '-c', 'user.name=Test', '-c', 'user.email=test@example.invalid', 'commit', '-q', '--allow-empty', '-m', 'graph');
   return { dir, commit: git(dir, 'rev-parse', 'HEAD'), cleanup: () => rmSync(dir, { recursive: true, force: true }) };
 }
+
+/**
+ * The files of a reference-size source graph for Q1: by default 10,000 nodes and 50,000 direct assertions,
+ * every assertion naming a component, cited by evidence spread over 100 files.
+ * @param {{nodes?: number, assertions?: number, files?: number}} [size] The graph size.
+ * @returns {Record<string, string>} Repository paths and their text, ready for createGraphSource.
+ */
+export function largeUsageGraphFiles({ nodes = 10000, assertions = 50000, files = 100 } = {}) {
+  const out = {};
+  const lines = [`@prefix : <${G}> . @prefix kit: <${KIT}> . @prefix rdfs: <http://www.w3.org/2000/01/rdf-schema#> .`,
+    ':manifest a kit:SourceKnowledgeGraph ; kit:schemaVersion 2 .',
+    ':covered a kit:GraphCoverage ; kit:pathSelector "**" ; kit:priority 0 ; kit:status kit:covered .'];
+  for (let f = 0; f < files; f++) {
+    const path = `src/file-${f}.ts`;
+    out[path] = Array.from({ length: 20 }, (_, i) => `export const line${i} = ${f};`).join('\n') + '\n';
+    for (let e = 0; e < 10; e++) {
+      lines.push(`:e-${f}-${e} a kit:GraphEvidence ; kit:path "${path}" ; kit:startLine ${e + 1} ; kit:endLine ${e + 2} ; kit:blobId "${blobId(out[path])}" ; kit:role kit:role-implementation .`);
+    }
+  }
+  for (let i = 0; i < nodes; i++) lines.push(`:n-${i} a kit:GraphNode ; kit:kind kit:${i % 2 ? 'source-file' : 'component'} ; rdfs:label "node ${i}" .`);
+  for (let i = 0; i < assertions; i++) {
+    const subject = (i * 2) % nodes, object = (i * 7 + 1) % nodes;
+    lines.push(`:a-${i} a kit:GraphAssertion ; kit:subject :n-${subject} ; kit:relationship kit:depends-on ; kit:object :n-${object} ; kit:basis kit:direct ; kit:evidence :e-${i % files}-${i % 10} .`);
+  }
+  out['ontology.config.json'] = JSON.stringify({ sourceGraph: { enabled: true, root: 'graph', evidence: { implementation: ['src/**'] } } });
+  out['graph/graph.ttl'] = `${lines.join('\n')}\n`;
+  return out;
+}
```

### 13.2 `test/usage-performance.test.mjs`

```js
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { projectSourceUsage } from '../src/usage.mjs';
import { renderUsage } from '../src/usage-format.mjs';
import { createGraphSource, largeUsageGraphFiles } from './fixtures/usage/source-graph.mjs';

test('Q1: projecting a reference-size source graph adds at most 60 seconds', { timeout: 180000 }, () => {
  const source = createGraphSource(largeUsageGraphFiles());
  try {
    const started = process.hrtime.bigint();
    const usage = projectSourceUsage({ checkout: source.dir, commit: source.commit, consent: { ok: true } });
    const text = renderUsage({ namespace: 'https://example.test/division#', catalogJson: '{}\n',
      sources: [{ id: 'example/large', origin: 'registered', url: source.dir, commit: source.commit, stale: false, usage }] });
    const seconds = Number(process.hrtime.bigint() - started) / 1e9;
    assert.equal(usage.status, 'available');
    assert.equal(usage.records.length, 50000);
    assert.ok(text.length > 0);
    assert.ok(seconds <= 60, `projection took ${seconds.toFixed(1)} s`);
  } finally { source.cleanup(); }
});

test('B13, B14: the documentation describes granted consent, its scope, withdrawal and history', () => {
  const docs = ['docs/usage-projection.md', 'GOVERNANCE.md'].map((path) => readFileSync(new URL(`../${path}`, import.meta.url), 'utf8'));
  for (const text of docs) {
    assert.match(text, /\.division-usage\.json/);
    assert.match(text, /every division the repository is granted to/);
    assert.match(text, /git history/);
  }
  assert.match(readFileSync(new URL('../AGENTS.md', import.meta.url), 'utf8'), /\.division-usage\.json/);
});
```

### 13.3 `docs/usage-projection.md`

```diff
--- a/docs/usage-projection.md
+++ b/docs/usage-projection.md
@@ -150,6 +150,10 @@
 Usage is off by default, and a source that has not consented is listed `not-published` without its graph being read.

 - **Registered source:** `"publishUsage": true` on its `sources.json` entry. Only the JSON value `true` counts. The change merges with current steward approval, after the source owner confirms that its usage evidence may be read by everyone who can read the division repository.
+- **Granted source:** a file `.division-usage.json` at the repository root, containing exactly `{ "schemaVersion": 1, "publishUsage": true }`, in a regular file of at most 16 KiB. No steward approval is needed. A missing file, or `publishUsage: false`, is `consent-absent`; any other content is `consent-invalid`. The file never affects the source's catalog import, and a division on an older template copy ignores it.
+- **Scope:** a granted source's consent names no division, so it covers every division the repository is granted to.
+- **Withdrawal:** removing consent removes the source's records from the next projection. Earlier projections stay in each division's git history; withdrawing consent does not remove them.
+- **Stale:** a granted source the catalog carries as stale keeps its last published usage unchanged, with `stale: true`. If there is none for the carried commit, it is `unavailable` with `source-not-readable`.

 ## Reading it

```

### 13.4 `GOVERNANCE.md`

```diff
--- a/GOVERNANCE.md
+++ b/GOVERNANCE.md
@@ -35,3 +35,5 @@
 `dist/usage.json` is the division's UsageProjection: the systems, components, dependencies, deployment resources and decisions that each consenting source's knowledge graph says it uses, with the evidence lines behind each one. [The usage projection format](docs/usage-projection.md) describes it. It is a generated file, built, checked and proposed with the catalog, and never edited by hand.

 Usage is off by default. A registered source publishes its usage only when its `sources.json` entry has `"publishUsage": true`; any other value means not published. That is a change to `sources.json`, so it merges only with current steward approval. Before the pull request is opened, the source owner confirms that its usage evidence (node labels, paths, line numbers and blob ids) may be read by everyone who can read this repository.
+
+A granted source's owner publishes its usage by committing `.division-usage.json`, containing exactly `{ "schemaVersion": 1, "publishUsage": true }`, at the root of the repository's default branch. No steward approval is needed. The consent covers every division the repository is granted to. Setting `publishUsage` to `false`, or deleting the file, withdraws it from the next sync; earlier projections stay in each division's git history. A granted source that the catalog carries as stale keeps its last published usage, marked stale.
```

### 13.5 `AGENTS.md`

```diff
--- a/AGENTS.md
+++ b/AGENTS.md
@@ -47,7 +47,7 @@

 Usage evidence is a separate consent. Set `"publishUsage": true` on a registered source's `sources.json` entry only with the source owner's confirmation, in the same visibility terms, that its usage evidence (node labels, paths, line numbers and blob ids) may be read by everyone who can read this repository. Leave it out otherwise; usage is off by default. [The usage projection format](docs/usage-projection.md) describes what is published.

-For a source owner who can add repositories to the division's source-read App, the single action is a grant: write `.division-ontology.json` (`schemaVersion`, `ontologyPath`, `namespace`) at the root of the source repository's default branch, then add the repository to the source-read App. Do not edit `sources.json` for this; steward registration stays the path for linked terms and for sources that cannot be granted. A granted source cannot carry links, and its namespace must not overlap the core's or another source's.
+For a source owner who can add repositories to the division's source-read App, the single action is a grant: write `.division-ontology.json` (`schemaVersion`, `ontologyPath`, `namespace`) at the root of the source repository's default branch, then add the repository to the source-read App. Do not edit `sources.json` for this; steward registration stays the path for linked terms and for sources that cannot be granted. A granted source cannot carry links, and its namespace must not overlap the core's or another source's. To publish a granted source's usage evidence, with the owner's confirmation, also write `.division-usage.json` (`schemaVersion` 1, `publishUsage` true) at the same root; its consent covers every division the repository is granted to.

 For an immediate sync, trigger `workflow_dispatch` on `Sync division catalog`, then report the workflow result or generated PR. A source validation or access failure needs its underlying cause fixed before retrying.

```

Commit: `test: bound usage projection cost and document granted consent`

**I3 boundary:** run `npm test`, push, and wait for CI to go green. Tick the build criteria on #446, open the build pull request that closes #446, and post the handoff to the user phase on #441. Then stop.
