// Feature #441 acceptance: one check per behaviour (B1–B27) and per quality attribute (Q1–Q6), driven through
// the commands and files a steward, a source owner and the converter use: the division build and check on
// throwaway divisions with real git sources, the merge and refresh policies, and the published documentation.
import test from 'node:test';
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import { readFileSync, readdirSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { coreNamespace, createFixtureDivision } from '../fixtures/onboarding/fixture-division.mjs';
import { G, KIT, SECRET_CONTENT, SECRET_DEFINITION, kitLineCount, largeUsageGraphFiles, usageGraphFiles } from '../fixtures/usage/source-graph.mjs';
import { evaluateMergePolicy } from '../../src/merge-policy.mjs';
import { classifyRefresh } from '../../src/refresh-policy.mjs';
import { GRANTED_CONSENT_PATH } from '../../src/usage.mjs';
import { validateProjection } from '../../src/usage-format.mjs';

const repoRoot = fileURLToPath(new URL('../../', import.meta.url));
const read = (path) => readFileSync(join(repoRoot, path), 'utf8');
const git = (cwd, ...args) => execFileSync('git', args, { cwd, encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] });
const REG = 'example/booking';
const GRANTED = 'example/granted';
const consentFile = (value) => ({ [GRANTED_CONSENT_PATH]: `${JSON.stringify(value)}\n` });
const yes = consentFile({ schemaVersion: 1, publishUsage: true });
const notTurtle = { ...usageGraphFiles(), 'graph/graph.ttl': '@prefix : <x> . this is not turtle' };
const sha256 = (text) => createHash('sha256').update(text).digest('hex');

/**
 * A throwaway division: registered sources as [id, sources.json extra, files], granted sources as [id, files].
 * Builds once and returns the projection, the build log and the division for further steps.
 */
async function steward({ registered = [], granted = [], division: settings } = {}) {
  const division = createFixtureDivision();
  for (const [id, extra, files] of registered) {
    division.addSource(id);
    division.commitSource(id, files);
    division.register(id, extra);
  }
  for (const [id, files] of granted) {
    division.addSource(id);
    division.commitSource(id, files);
    division.grant(id);
  }
  if (settings) {
    const path = join(division.root, 'division.json');
    writeFileSync(path, JSON.stringify({ ...JSON.parse(readFileSync(path, 'utf8')), ...settings }));
  }
  const lines = [];
  await division.run('build', { log: (line) => lines.push(line) });
  const text = division.dist('usage.json');
  const projection = JSON.parse(text);
  const entry = (id) => projection.sources.find((source) => source.id === id);
  return { division, text, projection, entry, lines };
}

async function withSteward(setup, check) {
  const run = await steward(setup);
  try { await check(run); } finally { run.division.cleanup(); }
}

const ids = (entry) => entry.records.map((record) => record.id).sort();
const pick = (entry) => ({ status: entry.status, reason: entry.reason, stale: entry.stale });

test('B1: every division gets a valid projection, with every source listed', async () => {
  await withSteward({}, ({ projection }) => {
    assert.deepEqual(validateProjection(projection), []);
    assert.deepEqual(projection.sources, []);
  });
  await withSteward({ registered: [[REG, {}, usageGraphFiles()]] }, ({ projection, entry }) => {
    assert.deepEqual(validateProjection(projection), []);
    assert.deepEqual(pick(entry(REG)), { status: 'not-published', reason: 'consent-absent', stale: false });
  });
});

test('B2: an opted-in source contributes assertion records whose nodes carry IRI, label and kind', async () => withSteward(
  { registered: [[REG, { publishUsage: true }, usageGraphFiles()]] }, ({ entry }) => {
    const source = entry(REG);
    assert.equal(source.status, 'available');
    const record = source.records.find((r) => r.id === G + 'a-depends');
    assert.deepEqual([record.subject, record.relationship, record.object], [G + 'orders-api', KIT + 'depends-on', G + 'pg']);
    const node = source.nodes.find((n) => n.iri === G + 'orders-api');
    assert.deepEqual([node.label, node.kind], ['orders-api', KIT + 'component']);
    for (const r of source.records.filter((x) => x.type === 'assertion')) {
      for (const iri of [r.subject, r.object]) assert.ok(source.nodes.some((n) => n.iri === iri), iri);
    }
  }));

test('B3: only assertions touching a usage kind are included', async () => withSteward(
  { registered: [[REG, { publishUsage: true }, usageGraphFiles()]] }, ({ entry }) => {
    assert.ok(ids(entry(REG)).includes(G + 'a-implements'), 'source-file implements component is included');
    assert.ok(!ids(entry(REG)).includes(G + 'a-calls'), 'symbol calls symbol is not');
  }));

test('B4: the relationship is recorded exactly as the source wrote it', async () => withSteward(
  { registered: [[REG, { publishUsage: true }, usageGraphFiles()]] }, ({ entry }) => {
    const record = entry(REG).records.find((r) => r.id === G + 'a-own-relationship');
    assert.equal(record.relationship, 'https://example.test/booking/relationships#reads-from');
  }));

test('B5: each source is identified by id, origin, URL and the catalog commit', async () => withSteward(
  { registered: [[REG, { publishUsage: true }, usageGraphFiles()]], granted: [[GRANTED, { ...usageGraphFiles(), ...yes }]] }, ({ division, entry }) => {
    const catalog = division.catalog();
    const registered = entry(REG);
    assert.equal(registered.origin, 'registered');
    assert.equal(registered.url, division.urlFor(REG));
    assert.equal(registered.commit, catalog.sources.find((s) => s.id === REG).commit);
    const granted = entry(GRANTED);
    assert.deepEqual([granted.origin, granted.url, granted.commit], ['granted', `https://github.com/${GRANTED}`, division.head(GRANTED)]);
  }));

/** Every evidence entry of every record, checked against the source repository at the recorded commit (B6, Q4). */
function verifyEvidence(division, source) {
  const dir = division.urlFor(source.id);
  let checked = 0;
  for (const record of source.records) {
    for (const e of record.evidence) {
      const text = git(dir, 'show', `${source.commit}:${e.path}`);
      assert.equal(git(dir, 'rev-parse', `${source.commit}:${e.path}`).trim(), e.blobId, e.path);
      assert.equal(e.lineCount, kitLineCount(text), e.path);
      assert.ok(e.startLine >= 1 && e.endLine >= e.startLine && e.endLine <= e.lineCount, `${e.path} ${e.startLine}-${e.endLine}`);
      checked++;
    }
  }
  return checked;
}

test('B6: every evidence entry identifies exact file content at the pinned commit', async () => withSteward(
  { registered: [[REG, { publishUsage: true }, usageGraphFiles()]] }, ({ division, entry }) => {
    assert.ok(verifyEvidence(division, entry(REG)) >= 6);
    const lastLine = entry(REG).records.find((r) => r.id === G + 'a-implements').evidence[0];
    assert.deepEqual([lastLine.path, lastLine.lineCount, lastLine.endLine], ['src/no-final-newline.ts', 2, 2]);
  }));

test('B7: evidence outside covered areas is dropped and counted, and the graph is still published', async () => withSteward(
  { registered: [[REG, { publishUsage: true }, usageGraphFiles({ uncoveredEvidence: true })]] }, ({ entry, lines }) => {
    const source = entry(REG);
    assert.equal(source.status, 'available');
    assert.ok(source.records.every((r) => r.evidence.every((e) => !e.path.startsWith('vendor/'))));
    assert.ok(!ids(source).includes(G + 'a-vendored'));
    assert.equal(source.leftOut.noCoveredEvidence, 1);
    assert.deepEqual(lines, [`${REG}: coverage: dropped 1 evidence entry outside covered areas`]);
  }));

test('B8: inferred assertions are never included', async () => withSteward(
  { registered: [[REG, { publishUsage: true }, usageGraphFiles()]] }, ({ entry }) => {
    const source = entry(REG);
    assert.ok(source.records.filter((r) => r.type === 'assertion').every((r) => r.basis === 'direct'));
    assert.ok(!ids(source).includes(G + 'a-depends-inferred') && !ids(source).includes(G + 'a-only-inferred'));
  }));

test('B9: left-out assertions are counted by reason', async () => withSteward(
  { registered: [[REG, { publishUsage: true }, usageGraphFiles()]] }, ({ entry }) => {
    assert.deepEqual(entry(REG).leftOut, { inferred: 2, noUsageKind: 1, noCoveredEvidence: 0 });
  }));

test('B10: decisions are carried as records in every design status', async () => withSteward(
  { registered: [[REG, { publishUsage: true }, usageGraphFiles()]] }, ({ entry }) => {
    const source = entry(REG);
    for (const [name, status] of [['adr-1', 'accepted'], ['adr-2', 'proposed']]) {
      const record = source.records.find((r) => r.id === G + name);
      assert.equal(record.type, 'decision');
      assert.equal(record.evidence[0].role, 'selected-document');
      assert.equal(source.nodes.find((n) => n.iri === G + name).designStatus, KIT + status);
    }
  }));

test('B11: usage is off by default, and an unconsented graph is read only to collect it', async () => withSteward(
  { registered: [[REG, {}, notTurtle]], granted: [[GRANTED, notTurtle]] }, ({ entry, lines }) => {
    assert.deepEqual(pick(entry(REG)), { status: 'not-published', reason: 'consent-absent', stale: false });
    assert.deepEqual(pick(entry(GRANTED)), { status: 'not-published', reason: 'consent-absent', stale: false });
    assert.ok(lines.every((line) => /: graph-invalid: /.test(line)), 'only collection reports the graphs (publish-full-source-graphs#B18)');
  }));

test('B12: a registered source opts in through its steward-reviewed registration, after owner confirmation', async () => {
  await withSteward({ registered: [[REG, { publishUsage: true }, usageGraphFiles()]] }, ({ entry }) => assert.equal(entry(REG).status, 'available'));
  const decision = evaluateMergePolicy({ changedPaths: ['sources.json'], classification: { mode: 'review', reasons: [] }, reviews: [], headSha: 'a'.repeat(40), stewardLogins: ['steward-one'] });
  assert.equal(decision.allowed, false);
  assert.match(read('AGENTS.md'), /"publishUsage": true[\s\S]*only with the source owner's confirmation/);
});

test('B13: a granted owner opts in with .division-usage.json and no division change', async () => withSteward(
  { granted: [[GRANTED, { ...usageGraphFiles(), ...yes }]] }, ({ division, entry }) => {
    assert.equal(entry(GRANTED).status, 'available');
    assert.equal(division.catalog().importStatus.find((row) => row.source === GRANTED).status, 'current');
    assert.deepEqual(JSON.parse(readFileSync(join(division.root, 'sources.json'), 'utf8')).sources, []);
  }));

test('B14: withdrawing consent removes the records from the next projection', async () => withSteward(
  { granted: [[GRANTED, { ...usageGraphFiles(), ...yes }]] }, async ({ division }) => {
    division.commitSource(GRANTED, consentFile({ schemaVersion: 1, publishUsage: false }));
    await division.run('build', { log: () => {} });
    const after = JSON.parse(division.dist('usage.json')).sources[0];
    assert.deepEqual({ ...pick(after), records: after.records }, { status: 'not-published', reason: 'consent-absent', stale: false, records: [] });
    for (const path of ['docs/usage-projection.md', 'GOVERNANCE.md']) assert.match(read(path), /git history/, path);
  }));

test('B15: the projection carries no definitions, file contents or loader messages', async () => withSteward(
  { registered: [[REG, { publishUsage: true }, usageGraphFiles()], ['example/broken', { publishUsage: true }, notTurtle]] }, ({ text, lines }) => {
    for (const secret of [SECRET_DEFINITION, SECRET_CONTENT, 'not turtle']) assert.ok(!text.includes(secret), secret);
    assert.ok(lines.some((line) => line.startsWith('example/broken: graph-invalid: ')), 'the message stays in the build log');
  }));

test('B16: a missing, disabled or invalid graph is listed with its status, and the build still publishes', async () => withSteward({
  registered: [
    ['example/absent', { publishUsage: true }, { 'ontology.config.json': '{"sourceGraph":{"enabled":true,"root":"graph"}}' }],
    ['example/disabled', { publishUsage: true }, { 'ontology.config.json': '{"sourceGraph":{"enabled":false}}' }],
    ['example/invalid', { publishUsage: true }, notTurtle],
  ],
}, ({ division, entry }) => {
  assert.deepEqual(pick(entry('example/absent')), { status: 'unavailable', reason: 'graph-absent', stale: false });
  assert.deepEqual(pick(entry('example/disabled')), { status: 'unavailable', reason: 'graph-not-enabled', stale: false });
  assert.deepEqual(pick(entry('example/invalid')), { status: 'invalid', reason: 'graph-invalid', stale: false });
  assert.equal(division.catalog().sources.length, 3);
}));

test('B17: the same inputs give the same bytes', async () => withSteward(
  { registered: [[REG, { publishUsage: true }, usageGraphFiles()]], granted: [[GRANTED, { ...usageGraphFiles(), ...yes }]] }, async ({ division, text }) => {
    await division.run('build', { log: () => {} });
    assert.equal(division.dist('usage.json'), text);
    assert.equal(text, JSON.stringify(JSON.parse(text), null, 2) + '\n');
  }));

test('B18: the check fails when the published projection is stale, and passes after a build', async () => withSteward(
  { registered: [[REG, { publishUsage: true }, usageGraphFiles()]] }, async ({ division }) => {
    await division.run('check', { log: () => {} });
    division.commitSource(REG, consentFile({ unrelated: true }));
    await assert.rejects(division.run('check', { log: () => {} }), /usage\.json/);
    await division.run('build', { log: () => {} });
    await division.run('check', { log: () => {} });
  }));

test('B19: the projection matches its documented format, and the documented example is valid', async () => withSteward(
  { registered: [[REG, { publishUsage: true }, usageGraphFiles()]] }, ({ projection }) => {
    assert.deepEqual(validateProjection(projection), []);
    assert.deepEqual(validateProjection({ ...projection, extra: 1 }).length > 0, true, 'an unknown field is refused');
    const example = /## Example[\s\S]*?```json\n([\s\S]*?)```/.exec(read('docs/usage-projection.md'))[1];
    assert.deepEqual(validateProjection(JSON.parse(example)), []);
  }));

test('B20: the projection names its division and the catalog it belongs to', async () => withSteward(
  { registered: [[REG, { publishUsage: true }, usageGraphFiles()]] }, ({ division, projection }) => {
    assert.equal(projection.division.namespace, coreNamespace);
    assert.equal(projection.catalog.sha256, sha256(division.dist('catalog.json')));
  }));

test('B21: the sync publishes the projection with the catalog, automatically when only generated files change', () => {
  const catalog = { schemaVersion: 1, core: { namespace: coreNamespace, version: '1', conceptCount: 0 }, sources: [], concepts: [], relations: [], rules: [], importStatus: [], links: [] };
  const classification = classifyRefresh({ previousCatalog: catalog, nextCatalog: catalog, previousNQuads: '', nextNQuads: '', changedPaths: ['dist/usage.json'] });
  assert.deepEqual(classification, { mode: 'automatic', reasons: [] });
  assert.equal(evaluateMergePolicy({ changedPaths: ['dist/usage.json', 'dist/catalog.json'], classification, reviews: [], headSha: 'a'.repeat(40), stewardLogins: ['steward-one'] }).allowed, true);
  assert.equal(evaluateMergePolicy({ changedPaths: ['dist/usage.json', 'README.md'], classification, reviews: [], headSha: 'a'.repeat(40), stewardLogins: ['steward-one'] }).allowed, false);
});

test('B22: a granted source whose access is removed is carried stale with its records unchanged', async () => withSteward(
  { granted: [[GRANTED, { ...usageGraphFiles(), ...yes }]] }, async ({ division, entry }) => {
    const before = entry(GRANTED);
    division.revoke(GRANTED);
    await division.run('build', { log: () => {} });
    const after = JSON.parse(division.dist('usage.json')).sources[0];
    assert.equal(after.stale, true);
    assert.deepEqual({ ...after, stale: false }, before);
    await division.run('check', { log: () => {} });
  }));

test('B23: every status can be told apart in one projection', async () => withSteward({
  registered: [
    ['example/available', { publishUsage: true }, usageGraphFiles()],
    ['example/not-published', {}, usageGraphFiles()],
    ['example/consent-invalid', { publishUsage: 'yes' }, usageGraphFiles()],
    ['example/disabled', { publishUsage: true }, { 'ontology.config.json': '{"sourceGraph":{"enabled":false}}' }],
    ['example/invalid', { publishUsage: true }, notTurtle],
  ],
  granted: [[GRANTED, { ...usageGraphFiles(), ...yes }]],
}, async ({ division }) => {
  division.revoke(GRANTED);
  await division.run('build', { log: () => {} });
  const projection = JSON.parse(division.dist('usage.json'));
  const keys = projection.sources.map((s) => `${s.status}/${s.reason}/${s.stale}`);
  assert.equal(new Set(keys).size, keys.length, keys.join(', '));
  assert.ok(keys.includes('available/null/true'), 'the stale source keeps its status and is flagged');
  assert.deepEqual(validateProjection(projection), []);
}));

test('B24: the projection is published only in the division repository', () => {
  const pages = read('.github/workflows/pages.yml');
  assert.deepEqual([...pages.matchAll(/^\s+path: (.+)$/gm)].map((m) => m[1].trim()), ['site']);
  const files = (dir) => readdirSync(join(repoRoot, dir), { withFileTypes: true }).flatMap((e) => (e.isDirectory() ? files(join(dir, e.name)) : [join(dir, e.name)]));
  for (const file of [...files('src/workspace'), ...files('site'), ...files('.github/workflows')]) assert.doesNotMatch(read(file), /usage\.json/, file);
});

test('B25: a consent problem is reported, never silent, and unused keys keep the answer', async () => withSteward({
  registered: [[REG, { publishUsage: 'yes' }, usageGraphFiles()]],
  granted: [[GRANTED, { ...usageGraphFiles(), ...consentFile({ schemaVersion: 1, publishUsage: true, note: 'approved by the owner' }) }]],
}, ({ entry, lines }) => {
  assert.deepEqual(pick(entry(REG)), { status: 'not-published', reason: 'consent-invalid', stale: false });
  assert.equal(entry(GRANTED).status, 'available');
  assert.deepEqual(lines, [
    `${REG}: consent-invalid: publishUsage in sources.json must be true or false, not a string`,
    `${GRANTED}: consent: .division-usage.json keys not used: note`,
  ]);
}));

test('B26: a granted owner can limit consent to named divisions', async () => {
  await withSteward({ granted: [[GRANTED, { ...usageGraphFiles(), ...consentFile({ schemaVersion: 1, publishUsage: true, divisions: [coreNamespace] }) }]] },
    ({ entry }) => assert.equal(entry(GRANTED).status, 'available'));
  await withSteward({ granted: [[GRANTED, { ...usageGraphFiles(), ...consentFile({ schemaVersion: 1, publishUsage: true, divisions: ['https://other.example/division#'] }) }]] },
    ({ entry, lines }) => {
      assert.deepEqual(pick(entry(GRANTED)), { status: 'not-published', reason: 'consent-absent', stale: false });
      assert.deepEqual(lines, [`${GRANTED}: consent-absent: .division-usage.json names other divisions, not ${coreNamespace}`]);
    });
});

test('B27: stewards choose what counts as usage, for every source', async () => withSteward({
  registered: [[REG, { publishUsage: true }, usageGraphFiles()]],
  granted: [[GRANTED, { ...usageGraphFiles(), ...yes }]],
  division: { usageKinds: [KIT + 'source-symbol', 'https://example.test/kinds#service'] },
}, ({ entry, lines }) => {
  for (const id of [REG, GRANTED]) {
    assert.deepEqual(ids(entry(id)), [G + 'a-calls', G + 'adr-1', G + 'adr-2'], id);
    assert.deepEqual(entry(id).leftOut, { inferred: 2, noUsageKind: 3, noCoveredEvidence: 0 }, id);
  }
  assert.deepEqual(lines, ['usage kinds: https://example.test/kinds#service is not an Ontology Kit kind']);
}));

test('Q1: a reference-size opted-in source adds at most 60 seconds to the build', { timeout: 600000 }, async () => {
  const timed = async (extra) => {
    const division = createFixtureDivision();
    try {
      division.addSource('example/large');
      division.commitSource('example/large', largeUsageGraphFiles());
      division.register('example/large', extra);
      const started = process.hrtime.bigint();
      await division.run('build', { log: () => {} });
      const seconds = Number(process.hrtime.bigint() - started) / 1e9;
      const source = JSON.parse(division.dist('usage.json')).sources[0];
      return { seconds, records: source.records.length };
    } finally { division.cleanup(); }
  };
  const without = await timed({});
  const withConsent = await timed({ publishUsage: true });
  assert.equal(withConsent.records, 50000);
  const added = withConsent.seconds - without.seconds;
  assert.ok(added <= 60, `the projection added ${added.toFixed(1)} s`);
});

test('Q2: two builds of the same inputs are byte-identical', async () => withSteward(
  { registered: [[REG, { publishUsage: true }, usageGraphFiles()]] }, async ({ division, text }) => {
    const clone = division.cloneRoot();
    await division.run('build', { root: clone, log: () => {} });
    assert.equal(division.dist('usage.json', clone), text);
  }));

test('Q3: distinctive definition and file text never reaches the projection', async () => withSteward(
  { registered: [[REG, { publishUsage: true }, usageGraphFiles()]], granted: [[GRANTED, { ...usageGraphFiles(), ...yes }]] }, ({ text }) => {
    assert.ok(text.includes('orders-api'), 'the fixture was projected');
    assert.ok(!text.includes(SECRET_DEFINITION) && !text.includes(SECRET_CONTENT));
  }));

test('Q4: every record in the acceptance fixtures verifies against its source at the pinned commit', async () => withSteward(
  { registered: [[REG, { publishUsage: true }, usageGraphFiles({ uncoveredEvidence: true })]], granted: [[GRANTED, { ...usageGraphFiles(), ...yes }]] }, ({ division, projection }) => {
    let checked = 0;
    for (const source of projection.sources) checked += verifyEvidence(division, source);
    assert.ok(checked >= 12, `${checked} evidence entries checked`);
  }));

test('Q5: the catalog outputs are byte-identical whether or not usage is published', async () => {
  const outputs = async (extra) => {
    const run = await steward({ registered: [[REG, extra, usageGraphFiles()]] });
    try { return ['catalog.json', 'catalog.md', 'combined.nq'].map((name) => run.division.dist(name)); } finally { run.division.cleanup(); }
  };
  const [without, withConsent] = [await outputs({}), await outputs({ publishUsage: true })];
  const commitFree = (files) => files.map((text) => text.replace(/[0-9a-f]{40}/g, '<commit>'));
  assert.deepEqual(commitFree(withConsent), commitFree(without));
  assert.ok(!without[0].includes('usage'), 'the catalog never mentions usage');
});

test('Q6: the documentation is plain Markdown with every rule in text and one complete example', () => {
  for (const path of ['docs/usage-projection.md', 'GOVERNANCE.md']) {
    const text = read(path);
    assert.doesNotMatch(text, /!\[|<img|<svg|```mermaid/, path);
  }
  const format = read('docs/usage-projection.md');
  for (const word of ['schemaVersion', 'catalog', 'sha256', 'leftOut', 'consent-absent', 'consent-invalid', 'graph-invalid', 'source-not-readable', 'usageKinds', 'divisions', 'DIVISION_ONTOLOGY_GIT_MAX_BUFFER_MB']) {
    assert.ok(format.includes(word), word);
  }
  assert.equal([...format.matchAll(/^## Example$/gm)].length, 1);
});
